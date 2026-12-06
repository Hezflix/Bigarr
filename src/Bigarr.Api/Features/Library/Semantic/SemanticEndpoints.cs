using Bigarr.Api.Infrastructure.Auth;
using Bigarr.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Bigarr.Api.Features.Library.Semantic;

public static class SemanticEndpoints
{
    public const int DefaultLimit = 5;

    public static IEndpointRouteBuilder MapSemanticSearch(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/library").WithTags("Library").RequireAuthorization(AuthPolicies.Api);
        group.MapGet("/semantic", (SemanticIndex index) => TypedResults.Ok(index.Status));
        group.MapPost("/semantic", (SemanticIndex index, IModelDownloader downloader) => TypedResults.Accepted("/api/v1/library/semantic", index.Enable(downloader.TotalBytes)));
        group.MapDelete("/semantic", (SemanticIndex index) => TypedResults.Ok(index.Disable()));
        group.MapGet("/search/related", RelatedAsync);
        return app;
    }

    /// <summary>
    /// Films and series whose overview matches a description ("a thief who steals secrets through dreams"), for the
    /// command palette, below the title matches. Empty when the feature is off, for a term under three words, and when
    /// nothing stands out from the rest of the library.
    /// </summary>
    /// <param name="kind">"movie" or "series": only that kind.</param>
    private static async Task<Ok<LibrarySearchResponse>> RelatedAsync(
        SemanticIndex index,
        BigarrDbContext db,
        CancellationToken ct,
        string? term = null,
        int limit = DefaultLimit,
        string? kind = null)
    {
        if (string.IsNullOrWhiteSpace(term))
        {
            return TypedResults.Ok(new LibrarySearchResponse([]));
        }

        limit = Math.Clamp(limit, 1, LibrarySearchEndpoints.MaxLimit);
        var only = LibrarySearchEndpoints.ParseKind(kind);
        var found = await Task.Run(() => index.Search(term, limit, only), ct);
        if (found.Count == 0)
        {
            return TypedResults.Ok(new LibrarySearchResponse([]));
        }

        var movieIds = found.Where(f => f.Key.Kind == LibraryItemKind.Movie).Select(f => f.Key.Id).ToList();
        var movies = (await db.Movies.AsNoTracking().Where(m => movieIds.Contains(m.Id)).Select(m => new { m.Id, m.Title, m.Year, m.Images }).ToListAsync(ct))
            .ToDictionary(m => m.Id, m => new LibrarySearchResult(LibraryItemKind.Movie, m.Id, m.Title, m.Year, LibrarySearchEndpoints.Poster(m.Images), null));
        var seriesIds = found.Where(f => f.Key.Kind == LibraryItemKind.Series).Select(f => f.Key.Id).ToList();
        var series = (await db.Series.AsNoTracking().Where(s => seriesIds.Contains(s.Id)).Select(s => new { s.Id, s.Title, s.Year, s.Images }).ToListAsync(ct))
            .ToDictionary(s => s.Id, s => new LibrarySearchResult(LibraryItemKind.Series, s.Id, s.Title, s.Year, LibrarySearchEndpoints.Poster(s.Images), null));

        // A film deleted since the last pass is still in the index: it is left out here.
        return TypedResults.Ok(new LibrarySearchResponse(
            [.. found.Select(f => (f.Key.Kind == LibraryItemKind.Movie ? movies : series).GetValueOrDefault(f.Key.Id)).OfType<LibrarySearchResult>()]));
    }
}
