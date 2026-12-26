using System.Text.Json;
using Bigarr.Api.Infrastructure.Auth;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;

namespace Bigarr.Api.Features.Search;

public static class SearchEndpoints
{
    public const int MaxQueryLength = 200;

    private const string JsonLines = "application/x-ndjson";

    public static IEndpointRouteBuilder MapSearch(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/search").WithTags("Search").RequireAuthorization(AuthPolicies.Api);

        // Interactive search: one round of indexer queries for the film, judged by every version (or one). A query
        // replaces the film's ids and titles with the user's own text (a film listed under another name or spelling).
        // includeQueries=true adds what each indexer was asked, URLs redacted (the "Show queries" view). indexerIds
        // (repeated) limits this one search to those indexers; absent, every indexer with interactive search on is asked.
        group.MapGet("/", async Task<Results<Ok<SearchResponse>, ValidationProblem, ProblemHttpResult>> (
            int? movieId, int? versionId, string? query, InteractiveSearchService search, CancellationToken ct, bool includeQueries = false, int[]? indexerIds = null) =>
        {
            if (InvalidFilmSearch(movieId, query) is { } invalid)
            {
                return TypedResults.ValidationProblem(invalid);
            }

            var result = await search.SearchAsync(movieId!.Value, versionId, query, ct, includeQueries, indexerIds);
            return result.IsSuccess ? TypedResults.Ok(result.Value!) : result.Failure!.ToProblem();
        });

        // The same search told as it goes, for the film page: one JSON object per line, what each indexer brought as soon as
        // it answers, then the complete answer. The indexers get the same requests; a client that leaves cancels them.
        group.MapGet("/stream", async Task<Results<EmptyHttpResult, ValidationProblem, ProblemHttpResult>> (
            int? movieId, int? versionId, string? query, InteractiveSearchService search, HttpResponse response, IOptions<JsonOptions> json, CancellationToken ct, bool includeQueries = false, int[]? indexerIds = null) =>
        {
            if (InvalidFilmSearch(movieId, query) is { } invalid)
            {
                return TypedResults.ValidationProblem(invalid);
            }

            var result = await search.SearchAsync(movieId!.Value, versionId, query, ct, includeQueries, indexerIds, WriteAsync);
            if (!result.IsSuccess)
            {
                return result.Failure!.ToProblem(); // refused before any indexer was asked, so nothing is written yet
            }

            await WriteAsync(new SearchProgressResponse([], [], [], result.Value!));
            return TypedResults.Empty;

            async Task WriteAsync(SearchProgressResponse line)
            {
                if (!response.HasStarted)
                {
                    response.ContentType = JsonLines;
                    response.Headers.CacheControl = "no-cache,no-store";
                    response.Headers["X-Accel-Buffering"] = "no"; // nginx would hold the lines back
                }

                await JsonSerializer.SerializeAsync(response.Body, line, json.Value.SerializerOptions, ct);
                await response.WriteAsync("\n", ct);
                await response.Body.FlushAsync(ct);
            }
        }).Produces<SearchProgressResponse>(StatusCodes.Status200OK, JsonLines);

        // Interactive search for a series: an episode (episodeId), a season (season) or the whole series (neither), judged
        // by every version of the series (or one). A query replaces the show's ids and titles with the user's own text.
        // indexerIds (repeated) limits this one search to those indexers, as for films.
        app.MapGet("/api/v1/series/{id:int}/search", async Task<Results<Ok<SeriesSearchResponse>, ValidationProblem, ProblemHttpResult>> (
                int id, int? episodeId, int? season, int? versionId, string? query, SeriesSearchService search, CancellationToken ct, bool orderSeason = false, bool includeQueries = false, int[]? indexerIds = null) =>
            {
                if (query?.Trim().Length > MaxQueryLength)
                {
                    return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["query"] = [$"The search text is limited to {MaxQueryLength} characters."] });
                }

                if (episodeId is not null && season is not null)
                {
                    return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["season"] = ["Search an episode or a season, not both."] });
                }

                var result = await search.SearchAsync(id, episodeId, season, versionId, query, ct, orderSeason, includeQueries, indexerIds);
                return result.IsSuccess ? TypedResults.Ok(result.Value!) : result.Failure!.ToProblem();
            })
            .WithTags("Search")
            .RequireAuthorization(AuthPolicies.Api);

        // Automatic search for one episode, asked by the user (the episode details): every version of the series searches it
        // now, monitored or not, and the best approved release is grabbed (picked in shadow mode); the outcome per version comes back.
        app.MapPost("/api/v1/series/{id:int}/episodes/{episodeId:int}/search", async Task<Results<Ok<List<SeriesAutomaticSearchResult>>, NotFound>> (
                int id, int episodeId, Infrastructure.Persistence.BigarrDbContext db, SeriesAutomaticSearchService search, CancellationToken ct) =>
            {
                var versionIds = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(
                    db.EpisodeTargets.Where(t => t.EpisodeId == episodeId && t.Episode.SeriesId == id && t.Episode.MovieLink == null)
                        .OrderBy(t => t.VersionId).Select(t => t.VersionId), ct);
                if (versionIds.Count == 0)
                {
                    return TypedResults.NotFound();
                }

                var results = new List<SeriesAutomaticSearchResult>();
                foreach (var versionId in versionIds)
                {
                    results.Add(await search.SearchEpisodesAsync(versionId, [episodeId], SearchTrigger.User, ct));
                }

                return TypedResults.Ok(results);
            })
            .WithTags("Search")
            .RequireAuthorization(AuthPolicies.Api);

        // Automatic search for chosen episodes of one version, asked by the user (the media checks' missing episodes): monitored
        // or not, searched now as a season when there are several, the best approved release grabbed; the outcome comes back.
        app.MapPost("/api/v1/series/{id:int}/versions/{versionId:int}/episodes/search", async Task<Results<Ok<SeriesAutomaticSearchResult>, NotFound, ValidationProblem>> (
                int id, int versionId, EpisodesSearchRequest request, Infrastructure.Persistence.BigarrDbContext db, SeriesAutomaticSearchService search, CancellationToken ct) =>
            {
                if (request.EpisodeIds is not { Count: > 0 } asked)
                {
                    return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["episodeIds"] = ["Give at least one episode."] });
                }

                // Only the episodes of this version of this series; a special a film owns is the film engine's.
                var episodeIds = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(
                    db.EpisodeTargets.Where(t => t.VersionId == versionId && t.Version.SeriesId == id && asked.Contains(t.EpisodeId) && t.Episode.MovieLink == null)
                        .Select(t => t.EpisodeId), ct);
                if (episodeIds.Count == 0)
                {
                    return TypedResults.NotFound();
                }

                return TypedResults.Ok(await search.SearchEpisodesAsync(versionId, episodeIds, SearchTrigger.User, ct));
            })
            .WithTags("Search")
            .RequireAuthorization(AuthPolicies.Api);

        // "Align season": the dry run (the season's release group and the episodes from another group), then the search
        // that replaces them with the group's release, asked by the user.
        app.MapGet("/api/v1/series/{id:int}/versions/{versionId:int}/seasons/{seasonNumber:int}/alignment", async Task<Results<Ok<SeasonAlignmentResponse>, NotFound>> (
                int id, int versionId, int seasonNumber, SeasonAlignmentService alignment, CancellationToken ct) =>
                await alignment.PreviewAsync(id, versionId, seasonNumber, ct) is { } preview ? TypedResults.Ok(preview) : TypedResults.NotFound())
            .WithTags("Search")
            .RequireAuthorization(AuthPolicies.Api);

        // "Keep as is": the automatic alignment leaves the season alone (the button still works).
        app.MapPut("/api/v1/series/{id:int}/versions/{versionId:int}/seasons/{seasonNumber:int}/alignment", async Task<Results<Ok<SeasonAlignmentResponse>, NotFound>> (
                int id, int versionId, int seasonNumber, SeasonAlignmentKeepRequest request, SeasonAlignmentService alignment, CancellationToken ct) =>
                await alignment.KeepAsync(id, versionId, seasonNumber, request.KeepAsIs, ct) is { } preview ? TypedResults.Ok(preview) : TypedResults.NotFound())
            .WithTags("Search")
            .RequireAuthorization(AuthPolicies.Api);

        // The release group the season aligns to: one of its files' groups, pinned; null goes back to the most files.
        app.MapPut("/api/v1/series/{id:int}/versions/{versionId:int}/seasons/{seasonNumber:int}/alignment/group", async Task<Results<Ok<SeasonAlignmentResponse>, NotFound, ProblemHttpResult>> (
                int id, int versionId, int seasonNumber, SeasonAlignmentGroupRequest request, SeasonAlignmentService alignment, CancellationToken ct) =>
                await alignment.PinAsync(id, versionId, seasonNumber, request.Group, ct) switch
                {
                    null => TypedResults.NotFound(),
                    { IsSuccess: true } ok => TypedResults.Ok(ok.Value!),
                    { } failed => failed.Failure!.ToProblem(),
                })
            .WithTags("Search")
            .RequireAuthorization(AuthPolicies.Api);

        // The dry run of the search below: the release it would grab for each off-group episode, nothing grabbed.
        app.MapPost("/api/v1/series/{id:int}/versions/{versionId:int}/seasons/{seasonNumber:int}/alignment/plan", async Task<Results<Ok<SeasonAlignmentPlanResponse>, NotFound>> (
                int id, int versionId, int seasonNumber, SeasonAlignmentService alignment, CancellationToken ct) =>
                await alignment.PlanAsync(id, versionId, seasonNumber, ct) is { } plan ? TypedResults.Ok(plan) : TypedResults.NotFound())
            .WithTags("Search")
            .RequireAuthorization(AuthPolicies.Api);

        app.MapPost("/api/v1/series/{id:int}/versions/{versionId:int}/seasons/{seasonNumber:int}/alignment", async Task<Results<Ok<SeasonAlignmentResult>, NotFound>> (
                int id, int versionId, int seasonNumber, SeasonAlignmentService alignment, CancellationToken ct) =>
                await alignment.AlignAsync(id, versionId, seasonNumber, ct) is { } result ? TypedResults.Ok(result) : TypedResults.NotFound())
            .WithTags("Search")
            .RequireAuthorization(AuthPolicies.Api);

        // Automatic search asked by the user: the best approved release is grabbed, one per version, and the outcome comes back.
        app.MapPost("/api/v1/movies/{id:int}/search", async Task<Results<Ok<List<AutomaticSearchResult>>, NotFound>> (
                int id, int? versionId, MovieQueries movies, AutomaticSearchService search, CancellationToken ct) =>
            {
                var versionIds = await movies.VersionIdsAsync(id, versionId, ct);
                if (versionIds is null)
                {
                    return TypedResults.NotFound();
                }

                return TypedResults.Ok(await search.SearchAsync(versionIds, SearchTrigger.User, ct));
            })
            .WithTags("Search")
            .RequireAuthorization(AuthPolicies.Api);

        var wanted = app.MapGroup("/api/v1/wanted").WithTags("Search").RequireAuthorization(AuthPolicies.Api);

        // filter is matched by name, case-insensitive (missing | cutoffUnmet); absent means both.
        wanted.MapGet("/", async Task<Results<Ok<WantedPageResponse>, ValidationProblem>> (string? filter, int? page, int? pageSize, WantedService service, CancellationToken ct) =>
        {
            if (!TryParseFilter(filter, out var kind))
            {
                return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["filter"] = [$"Unknown filter '{filter}'."] });
            }

            return TypedResults.Ok(await service.PageAsync(kind, page ?? 1, pageSize ?? 50, ct));
        });

        // Queues an automatic search for everything on the list, backoff ignored: the user asked. Runs in the background, one version at a time.
        wanted.MapPost("/search", async Task<Results<Accepted<WantedSearchResponse>, ValidationProblem>> (string? filter, WantedService service, SearchQueue queue, CancellationToken ct) =>
        {
            if (!TryParseFilter(filter, out var kind))
            {
                return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["filter"] = [$"Unknown filter '{filter}'."] });
            }

            var versionIds = await service.VersionIdsAsync(kind, ct);
            var queued = versionIds.Count(id => queue.TryEnqueue(id, SearchTrigger.User));
            return TypedResults.Accepted("/api/v1/wanted", new WantedSearchResponse(queued));
        });

        return app;
    }

    private static Dictionary<string, string[]>? InvalidFilmSearch(int? movieId, string? query) =>
        movieId is null or <= 0 ? new Dictionary<string, string[]> { ["movieId"] = ["A movie id is required."] }
        : query?.Trim().Length > MaxQueryLength ? new Dictionary<string, string[]> { ["query"] = [$"The search text is limited to {MaxQueryLength} characters."] }
        : null;

    internal static bool TryParseFilter(string? filter, out WantedFilter? kind)
    {
        kind = null;
        if (string.IsNullOrWhiteSpace(filter))
        {
            return true;
        }

        if (Enum.TryParse<WantedFilter>(filter, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed))
        {
            kind = parsed;
            return true;
        }

        return false;
    }
}

/// <summary>Small read helper so the search endpoints do not depend on the Movies slice's service.</summary>
public sealed class MovieQueries(Infrastructure.Persistence.BigarrDbContext db)
{
    /// <summary>Every version of the film, or the one asked; null when the film (or that version) does not exist.</summary>
    public async Task<List<int>?> VersionIdsAsync(int movieId, int? versionId, CancellationToken ct)
    {
        var ids = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(
            db.MovieVersions.Where(v => v.MovieId == movieId).OrderByDescending(v => v.IsDefault).ThenBy(v => v.Id).Select(v => v.Id), ct);
        if (ids.Count == 0)
        {
            return null;
        }

        if (versionId is not null)
        {
            return ids.Contains(versionId.Value) ? [versionId.Value] : null;
        }

        return ids;
    }
}

/// <summary>The episodes to search, by their shared ids.</summary>
public sealed record EpisodesSearchRequest(List<int>? EpisodeIds);
