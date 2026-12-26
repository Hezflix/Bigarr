using Bigarr.Api.Features.Downloads;
using Bigarr.Api.Infrastructure.Decision;
using Bigarr.Api.Infrastructure.Indexers;
using Bigarr.Api.Infrastructure.Matching;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Api.Infrastructure.Tv;
using Bigarr.Decision;
using Bigarr.Decision.CustomFormats;
using Bigarr.Domain.Indexers;
using Bigarr.Domain.Tv;
using Microsoft.EntityFrameworkCore;

namespace Bigarr.Api.Features.Search;

/// <param name="Picked">Releases recorded as shadow picks (shadow mode).</param>
/// <param name="Covered">Wanted episodes a picked or grabbed release covers.</param>
/// <param name="FallbackSeasons">Seasons the whole-series request left uncovered, searched one by one afterwards.</param>
public sealed record SeriesAutomaticSearchResult(
    int SeriesId,
    string SeriesTitle,
    int VersionId,
    string VersionName,
    int Wanted,
    int Covered,
    int Picked,
    int Grabbed,
    int Releases,
    List<int> FallbackSeasons,
    string? Detail);

/// <summary>
/// The whole-series rule (decision 7, 2026-11-10) shared by the automatic and the interactive search: one request by the
/// show's ids first (an ended show often has a complete-series pack), then, for every season still not covered by an
/// acceptable release, Sonarr's season-by-season search.
/// </summary>
public static class WholeSeriesSearch
{
    /// <summary>
    /// The seasons to search one by one after the whole-series request: those holding an episode of <paramref name="wanted"/>
    /// that no acceptable release covers, in order.
    /// </summary>
    public static List<int> UncoveredSeasons(IEnumerable<Episode> wanted, IReadOnlySet<int> coveredEpisodeIds)
    {
        ArgumentNullException.ThrowIfNull(wanted);
        ArgumentNullException.ThrowIfNull(coveredEpisodeIds);

        return wanted.Where(e => !coveredEpisodeIds.Contains(e.Id)).Select(e => e.SeasonNumber).Distinct().Order().ToList();
    }

    /// <summary>Every indexer, every criterion, the releases deduplicated per indexer and guid.</summary>
    /// <param name="keepFound">Keep what an indexer found before it failed (<see cref="IndexerQueries.RunKeepingFoundAsync"/>): interactive search only.</param>
    public static async Task<(List<ReleaseInfo> Releases, List<IndexerQueryResult> Results)> QueryAsync(
        IReadOnlyList<Indexer> indexers,
        IReadOnlyList<SeriesSearchCriteria> criteria,
        IndexerGateway gateway,
        CancellationToken ct,
        bool keepFound = false)
    {
        ArgumentNullException.ThrowIfNull(gateway);

        var results = keepFound
            ? await IndexerQueries.RunKeepingFoundAsync(indexers, AskAsync, ct)
            : await IndexerQueries.RunAsync(indexers, (indexer, token) => AskAsync(indexer, null, token), ct);
        return (results.SelectMany(r => r.Releases).ToList(), results.ToList());

        async Task<IReadOnlyList<ReleaseInfo>> AskAsync(Indexer indexer, Action<IReadOnlyList<ReleaseInfo>>? answered, CancellationToken token)
        {
            var found = new Dictionary<string, ReleaseInfo>(StringComparer.Ordinal);
            foreach (var one in criteria)
            {
                using var step = IndexerRequestTrace.Step(one.Step);
                foreach (var release in await gateway.SearchSeriesAsync(indexer, one, token, answered))
                {
                    found.TryAdd(release.Guid, release);
                }
            }

            return found.Values.ToList();
        }
    }
}

/// <summary>
/// Automatic search for series versions. <see cref="SearchAsync"/> is Sonarr's series search (the one it runs when a show
/// is added with "search for missing episodes"): the monitored, aired episodes without a file are wanted; the show is
/// asked for by its ids first, then season by season for whatever that left uncovered (<see cref="WholeSeriesSearch"/>).
/// <see cref="SearchEpisodesAsync"/> is Sonarr's bulk episode search (missing, cutoff unmet, a failed download, a refresh):
/// the episodes asked are grouped by season, a season with several of them is asked as a season (packs welcome), a lone
/// episode as an episode; when the set holds at least two whole seasons the show is asked by its ids first, as above.
/// Each round judges every release with the automatic rules for the version and takes the best ones without overlapping
/// episodes (the RSS order: quality, custom format score, the season's release group, revision, packs first, fewer episodes, indexer priority,
/// seeders), through <see cref="GrabService"/>: in shadow mode they become picks. A release matched on the series' order
/// only and confirmed by nothing is held for the user (<see cref="HeldReleaseService"/>).
/// </summary>
public sealed class SeriesAutomaticSearchService(
    BigarrDbContext db,
    SeriesTargetsFactory targetsFactory,
    CustomFormatScorer scorer,
    IndexerGateway gateway,
    Indexers.IndexerService indexerService,
    GrabService grabs,
    HeldReleaseService held,
    TimeProvider time,
    ILogger<SeriesAutomaticSearchService> logger)
{
    public async Task<List<SeriesAutomaticSearchResult>> SearchAsync(IReadOnlyCollection<int> versionIds, SearchTrigger trigger, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(versionIds);

        var results = new List<SeriesAutomaticSearchResult>();
        var versions = await db.SeriesVersions.AsNoTracking().Where(v => versionIds.Contains(v.Id)).Select(v => new { v.Id, v.SeriesId }).ToListAsync(ct);
        if (versions.Count == 0)
        {
            return results;
        }

        var context = await ContextAsync(trigger, ct);
        foreach (var version in versions.OrderBy(v => v.Id))
        {
            ct.ThrowIfCancellationRequested();
            results.Add(await SearchOneAsync(version.SeriesId, version.Id, null, context, ct));
        }

        return results;
    }

    /// <summary>
    /// Searches the given episodes for one version: those monitored (any, when the user asked) and without an active
    /// download. An episode with a file stays wanted: the version's profile decides whether a release upgrades it.
    /// </summary>
    /// <param name="align">
    /// An "Align season" search: these seasons are realigned on their release group, and only releases of that group
    /// are taken (<see cref="SeasonGroups.Realigns"/>).
    /// </param>
    /// <param name="plan">
    /// A dry run: the releases the search would grab are added here instead, and nothing is written (no grab, no held
    /// release, no search backoff). The result's grabbed and picked counts stay at zero; its covered count is what the
    /// plan covers.
    /// </param>
    public async Task<SeriesAutomaticSearchResult> SearchEpisodesAsync(int versionId, IReadOnlyCollection<int> episodeIds, SearchTrigger trigger, CancellationToken ct, IReadOnlySet<int>? align = null, List<SeriesPlannedGrab>? plan = null)
    {
        ArgumentNullException.ThrowIfNull(episodeIds);
        var seriesId = await db.SeriesVersions.AsNoTracking().Where(v => v.Id == versionId).Select(v => (int?)v.SeriesId).FirstOrDefaultAsync(ct);
        if (seriesId is null)
        {
            return new SeriesAutomaticSearchResult(0, string.Empty, versionId, string.Empty, 0, 0, 0, 0, 0, [], "Version not found.");
        }

        return await SearchOneAsync(seriesId.Value, versionId, episodeIds.ToHashSet(), await ContextAsync(trigger, ct), ct, align, plan);
    }

    private sealed record SearchContext(SearchTrigger Trigger, string TriggerName, List<Indexer> Indexers, ReleaseEvaluator Evaluator, CustomFormatCalculator Calculator);

    private async Task<SearchContext> ContextAsync(SearchTrigger trigger, CancellationToken ct) => new(
        trigger,
        AutomaticSearchService.TriggerName(trigger),
        await db.Indexers.AsNoTracking().Where(i => i.EnableAutomaticSearch).OrderBy(i => i.Priority).ToListAsync(ct),
        trigger == SearchTrigger.User ? ReleaseEvaluator.Interactive() : ReleaseEvaluator.Automatic(),
        await scorer.CalculatorAsync(ct));

    /// <summary>At least two seasons asked whole (every aired episode of the season): worth one request by the show's ids first.</summary>
    public static bool IsBigGap(IReadOnlyCollection<Episode> wanted, IReadOnlyCollection<Episode> all, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(wanted);
        ArgumentNullException.ThrowIfNull(all);
        var ids = wanted.Select(e => e.Id).ToHashSet();
        return wanted.Select(e => e.SeasonNumber).Where(n => n > 0).Distinct()
            .Count(season => all.Where(e => e.SeasonNumber == season && e.HasAired(now)).All(e => ids.Contains(e.Id))) >= 2;
    }

    private async Task<SeriesAutomaticSearchResult> SearchOneAsync(int seriesId, int versionId, IReadOnlySet<int>? asked, SearchContext context, CancellationToken ct, IReadOnlySet<int>? align = null, List<SeriesPlannedGrab>? plan = null)
    {
        var targets = await targetsFactory.LoadAsync(seriesId, ct);
        var version = targets?.Series.Versions.FirstOrDefault(v => v.Id == versionId);
        if (targets is null || version is null)
        {
            return new SeriesAutomaticSearchResult(seriesId, string.Empty, versionId, string.Empty, 0, 0, 0, 0, 0, [], "Version not found.");
        }

        var series = targets.Series;
        var now = time.GetUtcNow().UtcDateTime;
        var user = context.Trigger == SearchTrigger.User;
        var wanted = (asked is null
                ? targets.Episodes.Where(e => e.HasAired(now) && targets.Slot(versionId, e.Id) is { } slot && slot.Target.Monitored && slot.File is null)
                : targets.Episodes.Where(e => asked.Contains(e.Id) && targets.Slot(versionId, e.Id) is { } slot && (user || slot.Target.Monitored)))
            .OrderBy(e => e.SeasonNumber).ThenBy(e => e.EpisodeNumber)
            .ToList();
        var indexers = context.Indexers;
        SeriesAutomaticSearchResult Done(int covered, int picked, int grabbed, int releases, List<int> fallback, string? detail) =>
            new(series.Id, series.Title, versionId, version.Name, wanted.Count, covered, picked, grabbed, releases, fallback, detail);

        if ((!version.Monitored && !user) || wanted.Count == 0)
        {
            return Done(0, 0, 0, 0, [], asked is null ? "No monitored, aired episode without a file." : "No monitored episode to search.");
        }

        if (indexers.Count == 0)
        {
            return Done(0, 0, 0, 0, [], "No indexer has automatic search enabled.");
        }

        var minimumSeeders = indexers.ToDictionary(i => i.Id, i => i.MinimumSeeders);
        var index = await targetsFactory.IndexForAsync(targets, ct);
        var wantedIds = wanted.Select(e => e.Id).ToHashSet();
        var taken = new HashSet<int>();
        var picked = 0;
        var grabbed = 0;
        var releasesSeen = 0;
        string? stop = null;
        var heldReleases = new List<(ReleaseInfo Release, SeriesJudgement Judgement)>();

        async Task RoundAsync(List<SeriesSearchCriteria> criteria, EpisodeSearchScope scope, bool orderFallback = false)
        {
            var (releases, results) = await WholeSeriesSearch.QueryAsync(indexers, criteria, gateway, ct);
            await indexerService.FillSeriesCategoriesAsync(results.Where(r => r.Error is null).Select(r => r.Indexer), ct);
            releasesSeen += releases.Count;
            var approved = new List<(ReleaseInfo Release, SeriesJudgement Judgement, ReleaseDecision Decision)>();
            foreach (var release in releases)
            {
                var parsed = SeriesReleaseJudge.TryParse(release.Title);
                if (parsed is null)
                {
                    continue;
                }

                var match = index.FindFor(targets.Indexed, parsed, release.TvdbId, release.ImdbId);
                SeriesMatchLog.ById(logger, match, parsed.SeriesTitle, release.TvdbId, release.ImdbId);
                if (match.Series is null || (release.TvdbId is { } tvdb && series.TvdbId is { } own && tvdb != own))
                {
                    continue;
                }

                var judgement = SeriesReleaseJudge.Judge(release, parsed, targets, match.SceneSeasonNumber, context.Calculator, context.Evaluator, minimumSeeders.GetValueOrDefault(release.IndexerId), scope, versionId, orderFallback: orderFallback, align: align);
                if (judgement.HeldReason is not null && HeldReleaseService.OnlyHeld(judgement, versionId) && judgement.Episodes.Any(e => wantedIds.Contains(e.Id)))
                {
                    heldReleases.Add((release, judgement));
                    logger.LogInformation("Series search ({Trigger}) for {Series} [{Version}]: {Title} held for a manual choice (matched on the series' order only)", context.TriggerName, series.Title, version.Name, release.Title);
                }

                if (judgement.IsMapped && judgement.Decisions.FirstOrDefault() is { Approved: true } decision && judgement.Episodes.Any(e => wantedIds.Contains(e.Id))
                    && (align is null || (decision.Target.Episodes is { } coverage && SeasonGroups.Realigns(judgement.Parsed?.ReleaseGroup, coverage))))
                {
                    approved.Add((release, judgement, decision));
                }
            }

            var ranked = ReleaseRanking.OrderSeries(
                    approved,
                    a => ProfileRanking.RankOf(a.Decision.Target.Profile, a.Judgement.Parsed?.Quality?.Quality?.Id ?? 0),
                    a => a.Decision.CustomFormatScore,
                    a => a.Decision.Target.Episodes is { } coverage && SeasonGroups.Matches(a.Judgement.Parsed?.ReleaseGroup, coverage),
                    a => a.Judgement.Parsed?.Quality?.Revision?.Version ?? 1,
                    a => a.Judgement.Parsed?.FullSeason ?? false,
                    a => a.Judgement.Episodes.Count,
                    _ => series.SeriesType == SeriesType.Anime,
                    a => a.Release.IndexerPriority,
                    a => a.Release.Seeders ?? 0)
                .ToList();
            foreach (var (release, judgement, decision) in ranked)
            {
                var episodeIds = judgement.Episodes.Select(e => e.Id).ToList();
                if (stop is not null || episodeIds.Any(taken.Contains))
                {
                    continue;
                }

                var choice = ReleaseRanking.SeasonGroupChoice(
                    ranked.First(r => ReferenceEquals(r.Release, release)),
                    ranked,
                    a => a.Decision.Target.Episodes,
                    a => a.Judgement.Parsed?.ReleaseGroup,
                    a => ProfileRanking.RankOf(a.Decision.Target.Profile, a.Judgement.Parsed?.Quality?.Quality?.Id ?? 0),
                    a => a.Decision.CustomFormatScore,
                    a => a.Judgement.Episodes.Select(e => e.Id));
                var request = GrabRequest.ForEpisodes(release, versionId, episodeIds, judgement.Numbering) with { SeasonGroup = choice };
                if (plan is not null)
                {
                    plan.Add(new SeriesPlannedGrab(request, judgement, decision));
                    taken.UnionWith(episodeIds);
                    continue;
                }

                var grab = await grabs.GrabAsync(request, context.TriggerName, ct);
                if (!grab.IsSuccess)
                {
                    var failure = grab.Failure!;
                    stop = failure.Detail is null ? failure.Title : $"{failure.Title}: {failure.Detail}";
                    logger.LogInformation("Series search ({Trigger}) for {Series} [{Version}]: {Title} not taken: {Reason}", context.TriggerName, series.Title, version.Name, release.Title, stop);
                    continue;
                }

                taken.UnionWith(episodeIds);
                if (grab.Value!.Shadow)
                {
                    picked++;
                }
                else
                {
                    grabbed++;
                }
            }
        }

        var fallback = new List<int>();
        if (asked is null || IsBigGap(wanted, targets.Episodes, now))
        {
            // 1. One request by the show's ids: a complete-series pack, or whatever the indexers return for the show.
            await RoundAsync(SeriesSearchCriteriaBuilder.ForSeries(series, targets.SceneNames), new EpisodeSearchScope(EpisodeSearchKind.Series, wantedIds, null, series.Title));

            // 2. Season by season for the seasons that request left with wanted episodes uncovered, like Sonarr.
            fallback = stop is null ? WholeSeriesSearch.UncoveredSeasons(wanted, taken) : [];
            foreach (var season in fallback)
            {
                var seasonEpisodes = targets.Episodes.Where(e => e.SeasonNumber == season).ToList();
                await RoundAsync(
                    SeriesSearchCriteriaBuilder.ForSeason(series, season, seasonEpisodes, targets.SceneNames),
                    new EpisodeSearchScope(EpisodeSearchKind.Season, seasonEpisodes.Select(e => e.Id).ToHashSet(), season, season == 0 ? "Specials" : $"Season {season}"));
                if (stop is not null)
                {
                    break;
                }
            }
        }
        else
        {
            // Sonarr's SearchForBulkEpisodes: one group per season; several episodes are a season search, one an episode search.
            foreach (var group in wanted.GroupBy(e => e.SeasonNumber).OrderBy(g => g.Key))
            {
                var open = group.Where(e => !taken.Contains(e.Id)).ToList();
                if (stop is not null || open.Count == 0)
                {
                    continue;
                }

                if (open.Count > 1)
                {
                    var seasonEpisodes = targets.Episodes.Where(e => e.SeasonNumber == group.Key).ToList();
                    await RoundAsync(
                        SeriesSearchCriteriaBuilder.ForSeason(series, group.Key, seasonEpisodes, targets.SceneNames),
                        new EpisodeSearchScope(EpisodeSearchKind.Season, open.Select(e => e.Id).ToHashSet(), group.Key, group.Key == 0 ? "Specials" : $"Season {group.Key}"));
                }
                else
                {
                    var episode = open[0];
                    await RoundAsync(
                        SeriesSearchCriteriaBuilder.ForEpisode(series, episode, targets.SceneNames),
                        new EpisodeSearchScope(EpisodeSearchKind.Episode, new HashSet<int> { episode.Id }, episode.SeasonNumber, GrabService.EpisodeLabel(episode)));
                }
            }
        }

        // 3. Still uncovered and the series shows another order: its seasons asked by the order's numbers,
        // the releases mapped on TVDB first, then on the order (a hit there confirmed by the release, else held).
        var uncovered = wanted.Where(e => !taken.Contains(e.Id)).ToList();
        if (stop is null && uncovered.Count > 0 && series.Ordering != EpisodeOrder.Tvdb)
        {
            var orderCriteria = SeriesSearchCriteriaBuilder.ForOrderSeasons(series, uncovered, targets.SceneNames);
            if (orderCriteria.Count > 0)
            {
                await RoundAsync(orderCriteria, new EpisodeSearchScope(EpisodeSearchKind.Season, uncovered.Select(e => e.Id).ToHashSet(), null, "order"), orderFallback: true);
            }
        }

        // Held releases cover what nothing grabbed; the ones whose episodes a grab now covers are not worth a look.
        var stillHeld = heldReleases.Where(h => !h.Judgement.Episodes.All(e => taken.Contains(e.Id))).ToList();
        if (stillHeld.Count > 0 && plan is null)
        {
            await held.RecordAsync(versionId, series.Id, stillHeld, context.TriggerName, ct);
        }

        // The backoff: a searched episode a release now covers starts over, the others wait longer.
        var covered = wanted.Count(e => taken.Contains(e.Id));
        var coveredTargets = wanted.Where(e => taken.Contains(e.Id)).Select(e => targets.Slot(versionId, e.Id)!.Target.Id).ToList();
        var emptyTargets = wanted.Where(e => !taken.Contains(e.Id)).Select(e => targets.Slot(versionId, e.Id)!.Target.Id).ToList();
        if (align is null && plan is null && (stop is null || covered > 0))
        {
            await db.AcquisitionTargets.Where(t => coveredTargets.Contains(t.Id)).ExecuteUpdateAsync(s => s.SetProperty(t => t.LastSearchAt, now).SetProperty(t => t.SearchAttempts, 0), ct);
            await db.AcquisitionTargets.Where(t => emptyTargets.Contains(t.Id)).ExecuteUpdateAsync(s => s.SetProperty(t => t.LastSearchAt, now).SetProperty(t => t.SearchAttempts, t => t.SearchAttempts + 1), ct);
        }

        logger.LogInformation(
            "Series search ({Trigger}) for {Series} [{Version}]: {Releases} release(s), {Covered}/{Wanted} wanted episode(s) covered, {Picked} pick(s), {Grabbed} grab(s){Fallback}",
            context.TriggerName, series.Title, version.Name, releasesSeen, covered, wanted.Count, picked, grabbed, fallback.Count == 0 ? string.Empty : $", seasons searched one by one: {string.Join(", ", fallback)}");
        return Done(covered, picked, grabbed, releasesSeen, fallback, stop ?? (stillHeld.Count > 0 ? $"{stillHeld.Count} release(s) matched on the series' order only, held for review (Activity → Held)." : null));
    }
}

/// <summary>A release a dry-run search would grab, with the judgement and the verdict that chose it.</summary>
public sealed record SeriesPlannedGrab(GrabRequest Request, SeriesJudgement Judgement, ReleaseDecision Decision);
