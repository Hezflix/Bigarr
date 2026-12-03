using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using Bigarr.Api.Features.Import;
using Bigarr.Api.Infrastructure.Media;
using Bigarr.Api.Tests.Search;
using Bigarr.Api.Tests.Series;
using Bigarr.Domain.Library;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using static Bigarr.Api.Tests.Import.ImportTestHelpers;

namespace Bigarr.Api.Tests.Import;

/// <summary>
/// A pack that splits one episode in two files: the manual import stitches them with ffmpeg (no re-encoding) into the
/// one file the episode gets. The clips are rendered by ffmpeg; without it installed only the refusals run.
/// </summary>
public sealed class SeriesMergeImportTests(SeriesApiFactory factory) : IClassFixture<SeriesApiFactory>, IDisposable
{
    private readonly string _bin = Directory.CreateTempSubdirectory("bigarr-merge-bin-").FullName;
    private readonly string _downloads = Directory.CreateTempSubdirectory("bigarr-merge-dl-").FullName;

    public void Dispose()
    {
        TryDelete(_bin);
        TryDelete(_downloads);
    }

    [Fact]
    public void The_concat_list_quotes_every_path()
    {
        var list = FfmpegConcatenator.ConcatList(["/dl/Show's.S01E01.part1.mkv", "/dl/b.mkv"]);

        Assert.Equal("file '/dl/Show'\\''s.S01E01.part1.mkv'\nfile '/dl/b.mkv'\n", list);
    }

    [Fact]
    public async Task Two_parts_become_one_episode_file_and_the_parts_stay_where_they_are()
    {
        var ffmpeg = ExecutableLocator.Find("ffmpeg");
        if (ffmpeg is null)
        {
            return; // no ffmpeg here: nothing to render or stitch
        }

        var client = await ClientAsync(factory);
        await ConfigureAsync(client);
        var series = await SeriesSetup.AddAsync(client, SeriesSearchTests.BreakingBad);
        var version = series.Versions.Single();
        var folder = Path.Combine(version.RootFolderPath, version.FolderName);
        var e01 = (await SeriesSetup.EpisodeAsync(client, series.Id, 4, 1)).Id;

        var pack = Directory.CreateDirectory(Path.Combine(_downloads, "Breaking.Bad.S04.1080p.WEB-DL-GRP")).FullName;
        var part1 = Path.Combine(pack, "Breaking.Bad.S04E01.Part.1.1080p.WEB-DL-GRP.mkv");
        var part2 = Path.Combine(pack, "Breaking.Bad.S04E02.Part.2.1080p.WEB-DL-GRP.mkv");
        await RenderAsync(ffmpeg, part1, "320x240");
        await RenderAsync(ffmpeg, part2, "320x240");

        // Copy mode: the parts stay for seeding; the stitched file is Bigarr's own and is moved in, never copied.
        var response = await client.PostAsJsonAsync("/api/v1/manualimport/series", new SeriesManualImportRequest([new SeriesManualImportItemRequest(part1, version.Id, [e01], PartPaths: [part2])], TransferMode.Copy), Json);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = Assert.Single((await response.Content.ReadFromJsonAsync<List<SeriesManualImportResultResponse>>(Json))!);
        Assert.True(result.Imported, result.Reason);
        Assert.Equal(["S04E01"], result.Episodes);
        Assert.Equal(part1, result.Path);

        Assert.True(File.Exists(part1));
        Assert.True(File.Exists(part2));
        Assert.True(File.Exists(result.DestinationPath));
        Assert.StartsWith(folder, result.DestinationPath, StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateDirectories(folder, ".bigarr-merge-*", SearchOption.AllDirectories));

        // Both parts' running time, in one file.
        var detail = (await client.GetFromJsonAsync<EpisodeFileDetailResponse>($"/api/v1/series/{series.Id}/episodefiles/{result.EpisodeFileId}", Json))!;
        Assert.NotNull(detail.MediaInfo?.RunTime);
        Assert.InRange(detail.MediaInfo.RunTime.Value.TotalSeconds, 3.5, 4.5);
    }

    [Fact]
    public async Task Parts_that_differ_are_refused_and_nothing_is_left_behind()
    {
        var ffmpeg = ExecutableLocator.Find("ffmpeg");
        if (ffmpeg is null)
        {
            return;
        }

        var client = await ClientAsync(factory);
        await ConfigureAsync(client);
        var series = await SeriesSetup.AddAsync(client, SeriesSearchTests.BreakingBad);
        var version = series.Versions.Single();
        var folder = Path.Combine(version.RootFolderPath, version.FolderName);
        var e03 = (await SeriesSetup.EpisodeAsync(client, series.Id, 4, 3)).Id;

        var part1 = Path.Combine(_downloads, "Breaking.Bad.S04E03.Part.1.mkv");
        var part2 = Path.Combine(_downloads, "Breaking.Bad.S04E03.Part.2.mkv");
        await RenderAsync(ffmpeg, part1, "320x240");
        await RenderAsync(ffmpeg, part2, "640x480");

        var response = await client.PostAsJsonAsync("/api/v1/manualimport/series", new SeriesManualImportRequest([new SeriesManualImportItemRequest(part1, version.Id, [e03], PartPaths: [part2])]), Json);
        var result = Assert.Single((await response.Content.ReadFromJsonAsync<List<SeriesManualImportResultResponse>>(Json))!);
        Assert.False(result.Imported);
        Assert.Contains("cannot be merged without re-encoding", result.Reason, StringComparison.Ordinal);
        Assert.Contains("320x240", result.Reason, StringComparison.Ordinal);
        Assert.Contains("640x480", result.Reason, StringComparison.Ordinal);
        Assert.False(Directory.Exists(folder) && Directory.EnumerateDirectories(folder, ".bigarr-merge-*", SearchOption.AllDirectories).Any());
    }

    [Fact]
    public async Task A_part_that_is_missing_or_listed_twice_is_refused()
    {
        var client = await ClientAsync(factory);
        await ConfigureAsync(client);
        var series = await SeriesSetup.AddAsync(client, SeriesSearchTests.BreakingBad);
        var version = series.Versions.Single();
        var e05 = (await SeriesSetup.EpisodeAsync(client, series.Id, 4, 5)).Id;
        var part1 = Path.Combine(_downloads, "Breaking.Bad.S04E05.Part.1.mkv");
        await File.WriteAllBytesAsync(part1, new byte[1024]);

        async Task<SeriesManualImportResultResponse> ImportAsync(List<string> parts)
        {
            var response = await client.PostAsJsonAsync("/api/v1/manualimport/series", new SeriesManualImportRequest([new SeriesManualImportItemRequest(part1, version.Id, [e05], PartPaths: parts)]), Json);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return Assert.Single((await response.Content.ReadFromJsonAsync<List<SeriesManualImportResultResponse>>(Json))!);
        }

        var missing = await ImportAsync([Path.Combine(_downloads, "gone.mkv")]);
        Assert.False(missing.Imported);
        Assert.StartsWith("Part not found", missing.Reason, StringComparison.Ordinal);

        var twice = await ImportAsync([part1]);
        Assert.False(twice.Imported);
        Assert.EndsWith("is listed twice.", twice.Reason, StringComparison.Ordinal);
        Assert.True(File.Exists(part1));
    }

    [Fact]
    public async Task The_concatenator_refuses_a_single_file()
    {
        var concatenator = new FfmpegConcatenator(Options.Create(new MediaOptions()), new FfprobeMediaInfoReader(Options.Create(new MediaOptions()), NullLogger<FfprobeMediaInfoReader>.Instance), NullLogger<FfmpegConcatenator>.Instance);

        var outcome = await concatenator.ConcatenateAsync(["/dl/a.mkv"], Path.Combine(_downloads, "out.mkv"), CancellationToken.None);

        Assert.False(outcome.Ok);
        Assert.False(File.Exists(Path.Combine(_downloads, "out.mkv")));
    }

    private async Task ConfigureAsync(HttpClient client)
    {
        var response = await client.PutAsJsonAsync("/api/v1/mediamanagement", new MediaManagementRequest(true, MediaManagementConfig.DefaultFileNameTemplate, MediaManagementConfig.DefaultFolderNameTemplate, TransferMode.HardlinkOrCopy, _bin, 7), Json);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    /// <summary>A two-second h264/AAC clip at <paramref name="size"/>.</summary>
    private static async Task RenderAsync(string ffmpeg, string path, string size)
    {
        var render = Process.Start(new ProcessStartInfo(ffmpeg)
        {
            ArgumentList =
            {
                "-v", "error", "-y",
                "-f", "lavfi", "-i", $"testsrc=duration=2:size={size}:rate=10",
                "-f", "lavfi", "-i", "sine=frequency=440:duration=2",
                "-c:v", "libx264", "-pix_fmt", "yuv420p", "-c:a", "aac", "-shortest",
                path,
            },
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        })!;
        var stderr = await render.StandardError.ReadToEndAsync();
        await render.WaitForExitAsync();
        Assert.True(render.ExitCode == 0, stderr);
    }
}
