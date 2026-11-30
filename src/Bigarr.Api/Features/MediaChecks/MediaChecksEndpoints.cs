namespace Bigarr.Api.Features.MediaChecks;

using Bigarr.Api.Infrastructure.Auth;

/// <summary>The media checks page: read-only lists computed from the files' media info.</summary>
public static class MediaChecksEndpoints
{
    public static IEndpointRouteBuilder MapMediaChecks(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/media-checks").WithTags("Media checks").RequireAuthorization(AuthPolicies.Api);

        group.MapGet("/season-codecs", (MediaChecksService checks, CancellationToken ct) => checks.SeasonCodecsAsync(ct));
        group.MapGet("/season-groups", (MediaChecksService checks, CancellationToken ct) => checks.SeasonGroupsAsync(ct));
        group.MapGet("/series-codecs", (MediaChecksService checks, CancellationToken ct) => checks.SeriesCodecsAsync(ct));
        group.MapGet("/season-gaps", (MediaChecksService checks, CancellationToken ct) => checks.SeasonGapsAsync(ct));

        // minVotes: TMDB votes a film needs to count as popular; years: how far back its release year may go.
        group.MapGet("/popular-h264", (int? minVotes, int? years, MediaChecksService checks, CancellationToken ct) =>
            checks.PopularH264Async(minVotes ?? MediaChecksService.DefaultMinVotes, years ?? MediaChecksService.DefaultYears, ct));

        return app;
    }
}
