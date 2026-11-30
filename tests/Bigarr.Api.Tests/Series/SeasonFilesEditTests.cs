using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Bigarr.Api.Features.Library;
using Bigarr.Api.Features.Series;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Api.Tests.Auth;
using Bigarr.Api.Tests.Persistence;
using Bigarr.Domain.History;
using Bigarr.Domain.Library;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Bigarr.Api.Tests.Series;

/// <summary>
/// Sonarr's bulk "edit files" on one season of a version: the single file's edit on each file, only the fields sent,
/// in one save. Each test boots its own app: the scan of the same show must not meet another test's.
/// </summary>
public sealed class SeasonFilesEditTests : IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private readonly string _root = Directory.CreateTempSubdirectory("bigarr-tv-season-edit-").FullName;
    private readonly SeriesScanApiFactory _factory = new();

    public void Dispose()
    {
        _factory.Dispose();
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // best effort
        }
    }

    [Fact]
    public async Task Only_the_fields_sent_change_and_each_file_keeps_the_others()
    {
        var (client, seriesId, versionId, before) = await ArrangeAsync();

        var response = await client.PutAsJsonAsync(SeasonUrl(seriesId, versionId, 1), new UpdateEpisodeFileRequest(Languages: ["japanese"]), Json);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var edit = (await response.Content.ReadFromJsonAsync<SeasonEpisodeFilesEditResponse>(Json))!;
        Assert.Equal(2, edit.Edited);
        Assert.Equal(["S01E01", "S01E02"], edit.Files.Select(f => f.Episodes));
        Assert.All(edit.Files, f => Assert.Equal(["Japanese"], f.Languages));

        // The release group and the quality differ per file, and stay each file's own.
        var after = await FilesAsync(client, seriesId);
        foreach (var code in new[] { "S01E01", "S01E02" })
        {
            Assert.Equal(before[code].ReleaseGroup, after[code].ReleaseGroup);
            Assert.Equal(before[code].QualityId, after[code].QualityId);
        }

        // Journaled per episode, with the languages only.
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BigarrDbContext>();
        var lines = await db.History.AsNoTracking().Where(h => h.EventType == HistoryEventType.FileEdited && h.SeriesId == seriesId).ToListAsync();
        Assert.Equal(["S01E01", "S01E02"], lines.Select(l => l.Data["episode"]).Order());
        Assert.All(lines, l => Assert.False(l.Data.ContainsKey("releaseGroup")));
        Assert.All(lines, l => Assert.False(l.Data.ContainsKey("quality")));
        Assert.All(lines, l => Assert.True(l.Data.ContainsKey("languages")));
    }

    [Fact]
    public async Task A_field_sent_applies_to_every_file_and_a_file_already_so_is_not_counted()
    {
        var (client, seriesId, versionId, before) = await ArrangeAsync();
        Assert.Equal("GRPA", before["S01E01"].ReleaseGroup);

        var response = await client.PutAsJsonAsync(SeasonUrl(seriesId, versionId, 1), new UpdateEpisodeFileRequest(ReleaseGroup: " GRPA ", QualityId: before["S01E01"].QualityId), Json);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var edit = (await response.Content.ReadFromJsonAsync<SeasonEpisodeFilesEditResponse>(Json))!;
        Assert.Equal(1, edit.Edited);
        Assert.All(edit.Files, f => Assert.Equal("GRPA", f.ReleaseGroup));
        Assert.All(edit.Files, f => Assert.Equal(before["S01E01"].QualityId, f.QualityId));
    }

    [Fact]
    public async Task The_files_of_other_seasons_are_left_alone()
    {
        var (client, seriesId, versionId, before) = await ArrangeAsync();

        var response = await client.PutAsJsonAsync(SeasonUrl(seriesId, versionId, 1), new UpdateEpisodeFileRequest(ReleaseGroup: "NEWGRP", Languages: ["German"]), Json);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var edit = (await response.Content.ReadFromJsonAsync<SeasonEpisodeFilesEditResponse>(Json))!;
        Assert.DoesNotContain(edit.Files, f => f.SeasonNumber != 1);
        var other = (await FilesAsync(client, seriesId))["S02E01"];
        Assert.Equal(before["S02E01"].ReleaseGroup, other.ReleaseGroup);
        Assert.Equal(before["S02E01"].Languages, other.Languages);
    }

    [Fact]
    public async Task A_hardlink_of_a_films_file_is_left_to_its_film()
    {
        var (client, seriesId, versionId, before) = await ArrangeAsync();
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BigarrDbContext>();
            var (_, version) = await TestData.SeedMovieAsync(db, 990302);
            var filmFile = TestData.NewFile(version, "Invented.Film.2020.1080p.BluRay.x264-GRPA.mkv");
            db.MediaFiles.Add(filmFile);
            await db.SaveChangesAsync();
            var linked = await db.EpisodeFiles.SingleAsync(f => f.Id == before["S01E01"].Id);
            linked.LinkedFromPath = "/data/movies/Invented Film (2020)/Invented.Film.2020.1080p.BluRay.x264-GRPA.mkv";
            linked.LinkedMediaFileId = filmFile.Id;
            await db.SaveChangesAsync();
        }

        var response = await client.PutAsJsonAsync(SeasonUrl(seriesId, versionId, 1), new UpdateEpisodeFileRequest(ReleaseGroup: "NEWGRP"), Json);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var edit = (await response.Content.ReadFromJsonAsync<SeasonEpisodeFilesEditResponse>(Json))!;
        Assert.Equal(1, edit.Edited);
        Assert.Equal(1, edit.SkippedFilmLinks);
        var after = await FilesAsync(client, seriesId);
        Assert.Equal("GRPA", after["S01E01"].ReleaseGroup);
        Assert.Equal("NEWGRP", after["S01E02"].ReleaseGroup);
    }

    [Fact]
    public async Task An_invalid_edit_is_refused_like_the_single_one_and_changes_nothing()
    {
        var (client, seriesId, versionId, before) = await ArrangeAsync();
        var url = SeasonUrl(seriesId, versionId, 1);

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(url, new UpdateEpisodeFileRequest(ReleaseGroup: "NEWGRP", QualityId: 0), Json)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(url, new UpdateEpisodeFileRequest(ReleaseGroup: "NEWGRP", QualityId: 999999), Json)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(url, new UpdateEpisodeFileRequest(ReleaseGroup: "NEWGRP", Languages: ["Klingon"]), Json)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(url, new UpdateEpisodeFileRequest(ReleaseGroup: new string('x', FileFactsEdit.MaxTextLength + 1)), Json)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync(SeasonUrl(seriesId, 999999, 1), new UpdateEpisodeFileRequest(ReleaseGroup: "NEWGRP"), Json)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync(SeasonUrl(999999, versionId, 1), new UpdateEpisodeFileRequest(ReleaseGroup: "NEWGRP"), Json)).StatusCode);

        var after = await FilesAsync(client, seriesId);
        Assert.All(after, f => Assert.Equal(before[f.Key].ReleaseGroup, f.Value.ReleaseGroup));
    }

    [Fact]
    public async Task A_season_without_files_is_an_empty_edit()
    {
        var (client, seriesId, versionId, _) = await ArrangeAsync();

        var response = await client.PutAsJsonAsync(SeasonUrl(seriesId, versionId, 3), new UpdateEpisodeFileRequest(ReleaseGroup: "NEWGRP"), Json);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var edit = (await response.Content.ReadFromJsonAsync<SeasonEpisodeFilesEditResponse>(Json))!;
        Assert.Equal(0, edit.Edited);
        Assert.Empty(edit.Files);
    }

    [Fact]
    public async Task An_anonymous_caller_cannot_edit_a_season()
    {
        var (_, seriesId, versionId, _) = await ArrangeAsync();
        var anonymous = _factory.CreateClient();

        var response = await anonymous.PutAsJsonAsync(SeasonUrl(seriesId, versionId, 1), new UpdateEpisodeFileRequest(ReleaseGroup: "NEWGRP"), Json);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private static string SeasonUrl(int seriesId, int versionId, int season) => $"/api/v1/series/{seriesId}/versions/{versionId}/seasons/{season}/episodefiles";

    private static async Task<Dictionary<string, EpisodeFileResponse>> FilesAsync(HttpClient client, int seriesId) =>
        (await client.GetFromJsonAsync<SeriesFilesResponse>($"/api/v1/series/{seriesId}/files", Json))!.Files.ToDictionary(f => f.Episodes);

    /// <summary>Breaking Bad with two season 1 files of different groups and qualities, and one season 2 file.</summary>
    private async Task<(HttpClient Client, int SeriesId, int VersionId, Dictionary<string, EpisodeFileResponse> Files)> ArrangeAsync()
    {
        var show = Path.Combine(_root, "Breaking Bad (2008)");
        var one = Directory.CreateDirectory(Path.Combine(show, "Season 01")).FullName;
        var two = Directory.CreateDirectory(Path.Combine(show, "Season 02")).FullName;
        File.WriteAllBytes(Path.Combine(one, "Breaking.Bad.S01E01.1080p.BluRay.x264-GRPA.mkv"), new byte[1024]);
        File.WriteAllBytes(Path.Combine(one, "Breaking.Bad.S01E02.720p.HDTV.x264-GRPB.mkv"), new byte[1024]);
        File.WriteAllBytes(Path.Combine(two, "Breaking.Bad.S02E01.720p.HDTV.x264-GRPA.mkv"), new byte[1024]);

        var client = _factory.CreateClientWithCookies();
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { username = BigarrApiFactory.AdminUsername, password = BigarrApiFactory.AdminPassword });
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);

        var root = await client.PostAsJsonAsync("/api/v1/rootfolders", new AddRootFolderRequest(_root, MediaKind.Series), Json);
        Assert.Equal(HttpStatusCode.Created, root.StatusCode);
        var rootId = (await root.Content.ReadFromJsonAsync<RootFolderResponse>(Json))!.Id;
        Assert.Equal(HttpStatusCode.Accepted, (await client.PostAsync($"/api/v1/rootfolders/{rootId}/scan", null)).StatusCode);
        await WaitAsync(client, $"/api/v1/rootfolders/{rootId}/scan");

        var series = (await client.GetFromJsonAsync<List<SeriesSummary>>("/api/v1/series", Json))!.Single(s => s.TvdbId == 81189);
        var files = await FilesAsync(client, series.Id);
        Assert.Equal(["S01E01", "S01E02", "S02E01"], files.Keys.Order());
        Assert.NotEqual(files["S01E01"].QualityId, files["S01E02"].QualityId);
        return (client, series.Id, files["S01E01"].VersionId, files);
    }

    private static async Task WaitAsync(HttpClient client, string statusUrl)
    {
        for (var attempt = 0; attempt < 600; attempt++)
        {
            var status = (await client.GetFromJsonAsync<ScanStatusResponse>(statusUrl, Json))!;
            if (status.State is ScanState.Completed or ScanState.Failed)
            {
                Assert.Null(status.Error);
                return;
            }

            await Task.Delay(50);
        }

        throw new TimeoutException($"{statusUrl} did not finish.");
    }
}
