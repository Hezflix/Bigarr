using System.Net;
using System.Net.Http.Json;
using Bigarr.Api.Features.Import;
using Bigarr.Api.Infrastructure.Media;
using Bigarr.Api.Tests.Auth;
using Bigarr.Domain.Library;
using static Bigarr.Api.Tests.Import.ImportTestHelpers;

namespace Bigarr.Api.Tests.Import;

/// <summary>
/// A film split in parts (CD1, CD2): the manual import stitches them with ffmpeg (no re-encoding) into the one file the
/// version gets. The clips are rendered by ffmpeg; without it installed only the refusals run.
/// </summary>
public sealed class FilmMergeImportTests(BigarrApiFactory factory) : IClassFixture<BigarrApiFactory>, IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("bigarr-film-merge-lib-").FullName;
    private readonly string _bin = Directory.CreateTempSubdirectory("bigarr-film-merge-bin-").FullName;
    private readonly string _downloads = Directory.CreateTempSubdirectory("bigarr-film-merge-dl-").FullName;

    public void Dispose()
    {
        TryDelete(_root);
        TryDelete(_bin);
        TryDelete(_downloads);
    }

    [Theory]
    [InlineData("Blade.Runner.1982.CD1.1080p.BluRay-GRP.mkv", "Blade.Runner.1982.1080p.BluRay-GRP.mkv")]
    [InlineData("Blade Runner (1982) [cd1].avi", "Blade Runner (1982).avi")]
    [InlineData("Blade Runner (1982) - Disc 1.mkv", "Blade Runner (1982).mkv")]
    [InlineData("blade.runner.disk01.mkv", "blade.runner.mkv")]
    [InlineData("Harry.Potter.and.the.Deathly.Hallows.Part.1.2010.mkv", "Harry.Potter.and.the.Deathly.Hallows.Part.1.2010.mkv")]
    [InlineData("CD1.mkv", "CD1.mkv")]
    [InlineData("Show.S01E01.1080p.mkv", "Show.S01E01.1080p.mkv")]
    public void The_merged_file_loses_the_disc_marker_of_the_first_part(string lead, string expected) =>
        Assert.Equal(expected, MergedParts.MergedName(lead));

    [Fact]
    public async Task CD1_and_CD2_become_the_film_s_one_file_and_the_parts_stay_where_they_are()
    {
        var ffmpeg = ExecutableLocator.Find("ffmpeg");
        if (ffmpeg is null)
        {
            return; // no ffmpeg here: nothing to render or stitch
        }

        var client = await ClientAsync(factory);
        var (hd, _) = await ProfilesAsync(client);
        var root = await AddRootAsync(client, _root);
        await ConfigureAsync(client);
        var movie = await AddMovieAsync(client, 78, hd, root.Id); // Blade Runner
        var version = movie.Versions.Single();
        try
        {
            var release = Directory.CreateDirectory(Path.Combine(_downloads, "Blade.Runner.1982.1080p.BluRay.x264-GRP")).FullName;
            var cd1 = Path.Combine(release, "Blade.Runner.1982.CD1.1080p.BluRay.x264-GRP.mkv");
            var cd2 = Path.Combine(release, "Blade.Runner.1982.CD2.1080p.BluRay.x264-GRP.mkv");
            await RenderClipAsync(ffmpeg, cd1, "320x240");
            await RenderClipAsync(ffmpeg, cd2, "320x240");

            // Copy mode: the parts stay for seeding; the stitched file is Bigarr's own and is moved in, never copied.
            var response = await client.PostAsJsonAsync("/api/v1/manualimport", new ManualImportRequest([new ManualImportItemRequest(cd1, version.Id, PartPaths: [cd2])], TransferMode.Copy), Json);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var result = Assert.Single((await response.Content.ReadFromJsonAsync<List<ManualImportResultResponse>>(Json))!);
            Assert.True(result.Imported, result.Reason);
            Assert.Equal(cd1, result.Path);

            Assert.True(File.Exists(cd1));
            Assert.True(File.Exists(cd2));
            var folder = Path.Combine(_root, "Blade Runner (1982)");
            Assert.Empty(Directory.EnumerateDirectories(folder, ".bigarr-merge-*", SearchOption.AllDirectories));

            var file = (await GetMovieAsync(client, movie.Id)).Versions.Single().File!;
            Assert.Equal(result.DestinationPath, file.Path);
            Assert.True(File.Exists(file.Path));
            Assert.NotNull(file.MediaInfo?.RunTime);
            Assert.InRange(file.MediaInfo.RunTime.Value.TotalSeconds, 3.5, 4.5);

            var imported = Assert.Single(await HistoryAsync(client, movie.Id, Bigarr.Domain.History.HistoryEventType.Imported));
            Assert.Equal(cd1, imported.Data["source"]);
            Assert.Equal($"{cd1} + {cd2}", imported.Data["mergedFrom"]);
        }
        finally
        {
            await client.DeleteAsync($"/api/v1/movies/{movie.Id}");
        }
    }

    [Fact]
    public async Task A_part_that_is_missing_is_refused_and_the_film_keeps_no_file()
    {
        var client = await ClientAsync(factory);
        var (hd, _) = await ProfilesAsync(client);
        var root = await AddRootAsync(client, _root);
        await ConfigureAsync(client);
        var movie = await AddMovieAsync(client, 335984, hd, root.Id); // Blade Runner 2049
        var version = movie.Versions.Single();
        try
        {
            var cd1 = Path.Combine(_downloads, "Blade.Runner.2049.2017.CD1.mkv");
            await File.WriteAllBytesAsync(cd1, new byte[1024]);

            var response = await client.PostAsJsonAsync("/api/v1/manualimport", new ManualImportRequest([new ManualImportItemRequest(cd1, version.Id, PartPaths: [Path.Combine(_downloads, "gone.CD2.mkv")])]), Json);
            var result = Assert.Single((await response.Content.ReadFromJsonAsync<List<ManualImportResultResponse>>(Json))!);
            Assert.False(result.Imported);
            Assert.StartsWith("Part not found", result.Reason, StringComparison.Ordinal);
            Assert.Null((await GetMovieAsync(client, movie.Id)).Versions.Single().File);
            Assert.True(File.Exists(cd1));
        }
        finally
        {
            await client.DeleteAsync($"/api/v1/movies/{movie.Id}");
        }
    }

    private async Task ConfigureAsync(HttpClient client)
    {
        var response = await client.PutAsJsonAsync("/api/v1/mediamanagement", new MediaManagementRequest(true, MediaManagementConfig.DefaultFileNameTemplate, MediaManagementConfig.DefaultFolderNameTemplate, TransferMode.HardlinkOrCopy, _bin, 7), Json);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
