using System.Net;
using System.Net.Http.Json;
using Bigarr.Api.Features.Import;
using Bigarr.Api.Features.MediaChecks;
using Bigarr.Api.Features.Search;
using Bigarr.Api.Features.Series;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Api.Tests.Series;
using Bigarr.Domain.Tv;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Bigarr.Api.Tests.Import.ImportTestHelpers;
using ParserQuality = Bigarr.Parsing.Qualities.Quality;

namespace Bigarr.Api.Tests.Search;

/// <summary>
/// "Align season" in another order than TVDB's: the order splits TVDB's season 5 in two (E01–E08 its season 5, E09–E16
/// its season 6), and alignment works on the order's seasons. The series page, the preview, Wanted, Media checks, pins
/// and "keep as is" all follow them; switching the order drops the order seasons' settings.
/// </summary>
public sealed class OrderSeasonAlignmentTests(SeasonAutoAlignmentApiFactory factory) : IClassFixture<SeasonAutoAlignmentApiFactory>
{
    [Fact]
    public async Task Alignment_follows_the_seasons_of_the_order_in_use()
    {
        var client = await ClientAsync(factory);
        var series = await SeriesSetup.AddAsync(client, SeriesSearchTests.BreakingBad);
        var version = series.Versions.Single();

        // TVDB season 5: OTHER for E01–E08 and E14–E16 (11 files, its majority), ROVERS for E09–E13 (5). In the order,
        // season 5 is all OTHER and season 6 is mostly ROVERS (5 files against 3).
        await SplitSeasonFiveAsync(series.Id, version.Id, n => n is >= 9 and <= 13 ? "ROVERS" : "OTHER");
        var ids = (await client.GetFromJsonAsync<List<EpisodeResponse>>($"/api/v1/series/{series.Id}/episodes", Json))!
            .Where(e => e.SeasonNumber == 5).ToDictionary(e => e.EpisodeNumber, e => e.Id);
        var otherInSix = new[] { 14, 15, 16 }.Select(n => ids[n]).ToList();
        await SetAutoAlignAsync(client, true);

        // The series page: TVDB's season 5 carries no group any more, the order's seasons do.
        var page = (await client.GetFromJsonAsync<SeriesResponse>($"/api/v1/series/{series.Id}", Json))!;
        var tvdb = page.Seasons.Single(s => s.SeasonNumber == 5).Versions.Single();
        Assert.Equal(((string?)null, 0, false), (tvdb.SeasonGroup, tvdb.OffGroupEpisodes, tvdb.MixedGroups));
        var order = page.OrderSeasonAlignment!;
        Assert.Equal(("OTHER", 0, false), Of(order, 5));
        Assert.Equal(("ROVERS", 3, true), Of(order, 6));

        // The preview of the order's season 6, with the order's numbers.
        var url = $"/api/v1/series/{series.Id}/versions/{version.Id}/seasons/6/alignment";
        var preview = (await client.GetFromJsonAsync<SeasonAlignmentResponse>(url, Json))!;
        Assert.Equal("ROVERS", preview.SeasonGroup);
        Assert.Equal(otherInSix, preview.Episodes.Select(e => e.EpisodeId));
        Assert.Equal(["S06E06", "S06E07", "S06E08"], preview.Episodes.Select(e => e.Label));

        // Wanted waits for ROVERS on the order's season 6 only, not for OTHER on TVDB's season 5.
        var wanted = await WantedAsync(client, series.Id);
        Assert.Equal(otherInSix.Order(), wanted.Select(w => w.EpisodeId).Order());
        Assert.All(wanted, w => Assert.Equal("ROVERS", w.AlignTo));

        // Media checks: the order's season 6 mixes groups, its season 5 does not (TVDB's season 5 would).
        var mixes = (await client.GetFromJsonAsync<SeasonGroupMixListResponse>("/api/v1/media-checks/season-groups", Json))!.Items
            .Where(i => i.Series.SeriesId == series.Id).ToList();
        var mix = Assert.Single(mixes);
        Assert.Equal((6, true), (mix.SeasonNumber, mix.Series.OrderSeasons));
        Assert.Equal([6, 7, 8], mix.Buckets.Single(b => b.Value == "OTHER").Episodes);

        // A pin and "keep as is" on the order's season; a season the order does not have is unknown.
        var pinned = await client.PutAsJsonAsync($"{url}/group", new SeasonAlignmentGroupRequest("OTHER"), Json);
        Assert.Equal(HttpStatusCode.OK, pinned.StatusCode);
        Assert.Equal("OTHER", (await pinned.Content.ReadFromJsonAsync<SeasonAlignmentResponse>(Json))!.PinnedGroup);
        Assert.Equal([9, 10, 11, 12, 13], (await WantedAsync(client, series.Id)).Select(w => w.EpisodeNumber).Order());
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(url, new SeasonAlignmentKeepRequest(true), Json)).StatusCode);
        Assert.Empty(await WantedAsync(client, series.Id));
        page = (await client.GetFromJsonAsync<SeriesResponse>($"/api/v1/series/{series.Id}", Json))!;
        var six = page.OrderSeasonAlignment!.Single(a => a.SeasonNumber == 6);
        Assert.Equal(("OTHER", "OTHER", true), (six.SeasonGroup, six.PinnedGroup, six.KeepAsIs));
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await client.PutAsJsonAsync($"/api/v1/series/{series.Id}/versions/{version.Id}/seasons/9/alignment", new SeasonAlignmentKeepRequest(true), Json)).StatusCode);

        // Back to TVDB's order: the order seasons' settings go, TVDB's season 5 has its group again.
        var apply = await client.PostAsJsonAsync($"/api/v1/series/{series.Id}/orders/apply", new OrderChoiceRequest(EpisodeOrder.Tvdb), Json);
        Assert.Equal(HttpStatusCode.OK, apply.StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BigarrDbContext>();
            Assert.False(await db.SeriesVersionOrderSeasons.AnyAsync(s => s.VersionId == version.Id));
        }

        page = (await client.GetFromJsonAsync<SeriesResponse>($"/api/v1/series/{series.Id}", Json))!;
        Assert.Null(page.OrderSeasonAlignment);
        Assert.Equal(("OTHER", 5), (page.Seasons.Single(s => s.SeasonNumber == 5).Versions.Single().SeasonGroup, page.Seasons.Single(s => s.SeasonNumber == 5).Versions.Single().OffGroupEpisodes));
    }

    private static (string? Group, int OffGroup, bool Mixed) Of(List<OrderSeasonAlignment> order, int season)
    {
        var state = order.Single(a => a.SeasonNumber == season);
        return (state.SeasonGroup, state.OffGroupEpisodes, state.MixedGroups);
    }

    private static async Task<List<SeriesWantedItemResponse>> WantedAsync(HttpClient client, int seriesId) =>
        (await client.GetFromJsonAsync<SeriesWantedPageResponse>($"/api/v1/series/wanted?filter=cutoffUnmet&seriesId={seriesId}&pageSize=200", Json))!
            .Items.Where(i => i.SeasonNumber == 5).ToList();

    private static async Task SetAutoAlignAsync(HttpClient client, bool on)
    {
        var current = (await client.GetFromJsonAsync<MediaManagementResponse>("/api/v1/mediamanagement", Json))!;
        var put = await client.PutAsJsonAsync("/api/v1/mediamanagement", new MediaManagementRequest(
            current.RenameFiles, current.FileNameTemplate, current.FolderNameTemplate, current.TransferMode, current.RecycleBinPath, current.RecycleBinRetentionDays,
            AlignSeasonGroups: on), Json);
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
    }

    /// <summary>TMDB's order on the show, splitting TVDB's season 5 at E09, and a file per episode of it.</summary>
    private async Task SplitSeasonFiveAsync(int seriesId, int versionId, Func<int, string> group)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BigarrDbContext>();
        var series = await db.Series.SingleAsync(s => s.Id == seriesId);
        series.Ordering = EpisodeOrder.TmdbDefault;
        foreach (var episode in await db.Episodes.Where(e => e.SeriesId == seriesId && e.SeasonNumber > 0).ToListAsync())
        {
            (episode.OrderSeasonNumber, episode.OrderEpisodeNumber) = episode.SeasonNumber == 5 && episode.EpisodeNumber >= 9
                ? (6, episode.EpisodeNumber - 8)
                : (episode.SeasonNumber, episode.EpisodeNumber);
        }

        var targets = await db.EpisodeTargets.Include(t => t.Episode)
            .Where(t => t.VersionId == versionId && t.Episode.SeriesId == seriesId && t.Episode.SeasonNumber == 5)
            .ToListAsync();
        foreach (var target in targets)
        {
            var number = target.Episode.EpisodeNumber;
            target.EpisodeFile = new EpisodeFile
            {
                VersionId = versionId,
                RelativePath = $"Season 5/Breaking Bad - S05E{number:00}.mkv",
                SeasonNumber = 5,
                Size = 4_000_000_000,
                QualityId = ParserQuality.Bluray1080p.Id,
                OriginalReleaseTitle = $"Breaking.Bad.S05E{number:00}.1080p.BluRay.x264-{group(number)}",
                ReleaseGroup = group(number),
            };
        }

        await db.SaveChangesAsync();
    }
}
