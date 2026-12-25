using System.Diagnostics;
using Bigarr.Api.Infrastructure;
using Bigarr.Api.Infrastructure.Decision;
using Bigarr.Api.Infrastructure.Indexers;
using Bigarr.Api.Infrastructure.Matching;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Decision;
using Bigarr.Decision.CustomFormats;
using Bigarr.Domain.Indexers;
using Bigarr.Domain.Movies;
using Microsoft.EntityFrameworkCore;
using ParserQuality = Bigarr.Parsing.Qualities.Quality;

namespace Bigarr.Api.Features.Search;

/// <summary>
/// Interactive search: every indexer in parallel, each release parsed, matched to the film, then judged by
/// every version of the film so the user sees the reasons, not just the verdict. The search is for the film: the version
/// a release goes to is chosen when grabbing, each release carries a suggested one.
/// </summary>
public sealed class InteractiveSearchService(BigarrDbContext db, TargetContextFactory contexts, CustomFormatScorer scorer, IndexerGateway gateway, TimeProvider time, ILogger<InteractiveSearchService> logger)
{
    private readonly ReleaseEvaluator _evaluator = ReleaseEvaluator.Interactive();

    /// <summary>Searches the film by its ids and titles, or by <paramref name="query"/> when the user typed one.</summary>
    /// <param name="includeQueries">Report what each indexer was asked (the "Show queries" view).</param>
    /// <param name="indexerIds">Only these indexers, for this one search; null or empty asks every enabled one.</param>
    public async Task<Result<SearchResponse>> SearchAsync(int movieId, int? versionId, string? query, CancellationToken ct, bool includeQueries = false, IReadOnlyCollection<int>? indexerIds = null)
    {
        var movie = await contexts.MoviesWithVersions().FirstOrDefaultAsync(m => m.Id == movieId, ct);
        if (movie is null)
        {
            return Failure.NotFound("Movie");
        }

        var versions = movie.Versions.OrderByDescending(v => v.IsDefault).ThenBy(v => v.Id).ToList();
        if (versionId is not null)
        {
            versions = versions.Where(v => v.Id == versionId).ToList();
            if (versions.Count == 0)
            {
                return Failure.NotFound("Version");
            }
        }

        var picked = await InteractiveIndexers.SelectAsync(db, indexerIds, ct);
        if (!picked.IsSuccess)
        {
            return picked.Failure!;
        }

        var indexers = picked.Value!;

        // The user's own words go out as they are: no ids, no year, no alternative titles, so every indexer gets a text query.
        query = string.IsNullOrWhiteSpace(query) ? null : query.Trim();
        var criteria = query is null ? CriteriaFor(movie) : MovieSearchCriteria.ForTitle(query);

        var trace = IndexerRequestTrace.Start(includeQueries);
        var stopwatch = Stopwatch.StartNew();
        var results = await IndexerQueries.RunAsync(indexers, (indexer, token) => gateway.SearchAsync(indexer, criteria, token), ct);
        logger.LogInformation("Interactive search for {Movie}{Query}: {Releases} release(s) from {Indexers} indexer(s) in {Elapsed} ms",
            movie.Title, query is null ? string.Empty : $" by text '{query}'", results.Sum(r => r.Releases.Count), indexers.Count, stopwatch.ElapsedMilliseconds);

        var ranked = await RankAsync(movie, versions, results.SelectMany(r => r.Releases), indexers.ToDictionary(i => i.Id, i => i.MinimumSeeders), ct);
        var releases = ranked.Select(r => r.Release).ToList();

        var errors = results.Where(r => r.Error is not null)
            .Select(r => new IndexerErrorResponse(r.Indexer.Id, r.Indexer.Name, r.Error!.Kind, r.Error.Message))
            .ToList();

        var queries = trace is null
            ? null
            : SearchQueryReports.Build(trace, indexers, releases.Select(r => (r.IndexerId, r.Versions.Count > 0, r.MatchesMovie && r.Versions.Count > 0, r.MatchesMovie && r.Versions.Any(v => v.Approved))));

        return Result<SearchResponse>.Ok(new SearchResponse(movie.Id, time.GetUtcNow().UtcDateTime, indexers.Count, releases, errors, query, queries));
    }

    /// <summary>
    /// Judges the rows of an earlier search again (after a grab, an import, an edit) without asking any indexer. An indexer
    /// switched off since still gives its minimum seeders and priority; one deleted since has no minimum left.
    /// </summary>
    public async Task<Result<SearchJudgeResponse>> JudgeAsync(int movieId, IReadOnlyList<SearchJudgeRow> rows, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var movie = await contexts.MoviesWithVersions().FirstOrDefaultAsync(m => m.Id == movieId, ct);
        if (movie is null)
        {
            return Failure.NotFound("Movie");
        }

        var versions = movie.Versions.OrderByDescending(v => v.IsDefault).ThenBy(v => v.Id).ToList();
        var indexers = await db.Indexers.AsNoTracking().ToDictionaryAsync(i => i.Id, ct);
        var releases = rows.Select(row =>
        {
            var indexer = indexers.GetValueOrDefault(row.IndexerId);
            return new ReleaseInfo
            {
                Guid = row.Guid,
                Title = row.Title,
                IndexerId = row.IndexerId,
                IndexerName = indexer?.Name ?? string.Empty,
                IndexerPriority = indexer?.Priority ?? Indexer.MaxPriority,
                Protocol = row.Protocol,
                Size = row.Size,
                InfoHash = row.InfoHash,
                Seeders = row.Seeders,
                PublishDate = row.PublishDate,
                TmdbId = row.TmdbId,
                ImdbId = row.ImdbId,
                Flags = row.Flags,
            };
        });

        var ranked = await RankAsync(movie, versions, releases, indexers.ToDictionary(i => i.Key, i => i.Value.MinimumSeeders), ct);
        return Result<SearchJudgeResponse>.Ok(new SearchJudgeResponse(movie.Id, ranked
            .Select(r => new JudgedRowResponse(r.Row, r.Release.CustomFormats, r.Release.MatchesMovie, r.Release.Rejections, r.Release.Versions, r.Release.SuggestedVersionId, r.Release.Picks ?? []))
            .ToList()));
    }

    /// <summary>Every release judged by every version, best first, with its position in <paramref name="found"/>.</summary>
    private async Task<List<(int Row, ReleaseResponse Release)>> RankAsync(Movie movie, List<MovieVersion> versions, IEnumerable<ReleaseInfo> found, Dictionary<int, int> minimumSeeders, CancellationToken ct)
    {
        var targets = await contexts.BuildForGrabAsync(movie, versions, ct);
        var calculator = await scorer.CalculatorAsync(ct);
        var picks = await ReleasePicks.LoadAsync(db, movie, ct);

        // Ranking: quality, then custom format score, then indexer priority, then seeders.
        return found
            .Select((release, row) => (Row: row, Release: Evaluate(release, movie, targets, minimumSeeders.GetValueOrDefault(release.IndexerId), calculator) with { Picks = picks.For(release.IndexerId, release.Guid, release.InfoHash, release.Title) }))
            .OrderByDescending(r => r.Release.MatchesMovie)
            .ThenByDescending(r => r.Release.Versions.Any(v => v.Approved))
            .ThenByDescending(r => ReleaseRanking.WeightOf(r.Release.QualityId))
            .ThenByDescending(r => r.Release.Versions.Count == 0 ? 0 : r.Release.Versions.Max(v => v.CustomFormatScore))
            .ThenByDescending(r => r.Release.RevisionVersion)
            .ThenBy(r => r.Release.IndexerPriority)
            .ThenByDescending(r => r.Release.Seeders ?? 0)
            .ToList();
    }

    /// <summary>What the indexers are asked: title, year, ids and every alternative title the metadata knows.</summary>
    public static MovieSearchCriteria CriteriaFor(Movie movie)
    {
        ArgumentNullException.ThrowIfNull(movie);
        return new MovieSearchCriteria(
            movie.Title,
            movie.Year,
            movie.ImdbId,
            movie.TmdbId,
            new[] { movie.OriginalTitle }.Concat(movie.AlternativeTitles.Select(a => a.Title)).Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t!).Distinct().ToList());
    }

    private ReleaseResponse Evaluate(ReleaseInfo release, Movie movie, List<TargetContext> contexts, int minimumSeeders, CustomFormatCalculator calculator)
    {
        var parsed = ReleaseMatcher.TryParse(release.Title);
        var mismatch = ReleaseMatcher.Match(parsed, release, movie);
        var formats = parsed is null ? [] : calculator.Match(CustomFormatScorer.ReleaseInput(parsed, release, movie.Year, movie.OriginalLanguage));

        // A release that is not the film is still judged: the user may know better (a film listed under another name)
        // and grab it by hand, and then wants to know which version it fits.
        var decisions = new List<ReleaseDecision>();
        if (parsed is not null)
        {
            var candidate = new ReleaseCandidate(release, parsed, minimumSeeders) { CustomFormatIds = formats.Select(f => f.Id).ToList() };
            decisions.AddRange(contexts.Select(context => _evaluator.Evaluate(candidate, context)));
        }

        var versions = decisions
            .Select(decision => new VersionDecisionResponse(
                decision.Target.Target.Id,
                ((MovieVersion)decision.Target.Target).Name,
                decision.Approved,
                decision.Rejections.Select(r => new RejectionResponse(r.Reason, r.Type == RejectionType.Temporary)).ToList(),
                decision.CustomFormatScore))
            .ToList();
        var suggested = VersionAttribution.Suggest(decisions)?.Target.Target.Id ?? contexts.FirstOrDefault()?.Target.Id;

        var quality = parsed?.Quality?.Quality ?? ParserQuality.Unknown;
        var revision = parsed?.Quality?.Revision;

        return new ReleaseResponse(
            release.Guid,
            release.Title,
            release.IndexerId,
            release.IndexerName,
            release.IndexerPriority,
            release.Protocol,
            release.Size,
            release.Seeders,
            release.Leechers,
            release.PublishDate,
            release.DownloadUrl,
            release.MagnetUrl,
            release.InfoUrl,
            release.InfoHash,
            release.Flags,
            quality.Id,
            quality.Name,
            quality.Resolution,
            revision?.Version ?? 1,
            revision?.IsRepack ?? false,
            string.IsNullOrWhiteSpace(parsed?.Edition) ? null : parsed!.Edition,
            string.IsNullOrWhiteSpace(parsed?.ReleaseGroup) ? null : parsed!.ReleaseGroup,
            parsed?.Languages?.Where(l => l.Id != 0).Select(l => l.Name).Where(n => n is not null).Cast<string>().ToList() ?? [], // Unknown is the parser's placeholder, not a language
            formats.Select(f => f.Name).ToList(),
            parsed?.PrimaryMovieTitle,
            parsed is { Year: > 0 } ? parsed.Year : null,
            mismatch is null,
            mismatch is null ? [] : [new RejectionResponse(mismatch, false)],
            versions,
            suggested,
            TmdbId: release.TmdbId,
            ImdbId: release.ImdbId);
    }
}
