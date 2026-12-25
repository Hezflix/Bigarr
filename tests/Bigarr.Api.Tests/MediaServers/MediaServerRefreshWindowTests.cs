using System.Net;
using System.Net.Http.Json;
using Bigarr.Api.Infrastructure.Events;
using Bigarr.Api.Infrastructure.MediaServers;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Api.Tests.Auth;
using Bigarr.Api.Tests.Compat;
using Bigarr.Api.Tests.Hosting;
using Bigarr.Domain.Events;
using Bigarr.Domain.Tv;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Bigarr.Api.Tests.MediaServers;

/// <summary>A season lands one episode at a time: the media server is told once per folder, not once per file.</summary>
public sealed class MediaServerRefreshWindowTests : IDisposable
{
    private const string Season1 = "/data/tv/Breaking Bad (2008)/Season 1";
    private const string Season2 = "/data/tv/Breaking Bad (2008)/Season 2";

    private readonly RefreshWindowClock _clock = new(hold: true);
    private readonly ConfiguredBigarrApiFactory _factory;

    public MediaServerRefreshWindowTests()
    {
        _factory = new ConfiguredBigarrApiFactory(null, null, time: _clock);
    }

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task Episodes_of_one_folder_make_one_scan_and_another_folder_its_own()
    {
        await using var jellyfin = await StartJellyfinAsync();

        // Season 2 comes last: once its window is open, every episode of season 1 has been through the listener.
        await PublishAsync([.. Enumerable.Range(1, 6).Select(e => $"{Season1}/E{e}.mkv"), $"{Season2}/E1.mkv"]);
        await WaitForWindowsAsync(2);
        Assert.Empty(Scans(jellyfin));

        _clock.Close();
        await jellyfin.WaitForAsync(r => IsScanOf(r, Season1));
        await jellyfin.WaitForAsync(r => IsScanOf(r, Season2));
        Assert.Equal(2, Scans(jellyfin).Count);
        Assert.Equal(2, _clock.Opened);
    }

    [Fact]
    public async Task A_file_landing_during_the_scan_makes_another_one()
    {
        using var answer = new ManualResetEventSlim();
        await using var jellyfin = await StartJellyfinAsync(() => answer.Wait(TimeSpan.FromSeconds(20)));

        await PublishAsync([$"{Season1}/E1.mkv"]);
        await WaitForWindowsAsync(1);
        _clock.Close();
        await jellyfin.WaitForAsync(r => IsScanOf(r, Season1));

        // The server has not answered the first scan yet.
        await PublishAsync([$"{Season1}/E2.mkv"]);
        await WaitForWindowsAsync(2);
        answer.Set();
        _clock.Close();
        await WaitUntilAsync(() => Scans(jellyfin).Count == 2);
    }

    [Fact]
    public async Task Stopping_with_an_open_window_ends_cleanly()
    {
        await using var jellyfin = await StartJellyfinAsync();
        await PublishAsync([$"{Season1}/E1.mkv"]);
        await WaitForWindowsAsync(1);

        var refresher = _factory.Services.GetServices<IHostedService>().OfType<MediaServerRefresher>().Single();
        await refresher.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.True(refresher.ExecuteTask!.IsCompletedSuccessfully);
        Assert.Empty(Scans(jellyfin));
    }

    private async Task<FakeHttpServer> StartJellyfinAsync(Action? beforeAnswer = null)
    {
        var jellyfin = await FakeHttpServer.StartAsync();
        jellyfin.Responder = _ =>
        {
            beforeAnswer?.Invoke();
            return new FakeHttpServer.Answer(204);
        };
        var session = await CompatTestHelpers.SessionAsync(_factory);
        var created = await session.PostAsJsonAsync("/api/v1/mediaservers", new { name = "Jellyfin", kind = "jellyfin", url = jellyfin.Url, token = "jf-key", enabled = true });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        return jellyfin;
    }

    private async Task PublishAsync(string[] files)
    {
        using var scope = _factory.Services.CreateScope();
        var outbox = scope.ServiceProvider.GetRequiredService<OutboxWriter>();
        var show = new SeriesRef(1, 81189, 1396, null, "Breaking Bad", 2008, SeriesType.Standard);
        var version = new SeriesVersionRef(2, "1080p", true, true, "HD", "/data/tv/Breaking Bad (2008)");
        foreach (var file in files)
        {
            outbox.Publish(new EpisodeFileImported(show, version, [new EpisodeRef(3, 1, 1, "Pilot")], new FileRef(4, file, "Bluray-1080p", 1), null, null, null, false, "Hardlinked"));
        }

        await scope.ServiceProvider.GetRequiredService<BigarrDbContext>().SaveChangesAsync();
    }

    private static bool IsScanOf(FakeHttpServer.Received request, string folder) =>
        request.Path == "/Library/Media/Updated" && request.Body.Contains(folder, StringComparison.Ordinal);

    private static List<FakeHttpServer.Received> Scans(FakeHttpServer server) => server.Requests.Where(r => r.Path == "/Library/Media/Updated").ToList();

    private Task WaitForWindowsAsync(int count) => WaitUntilAsync(() => _clock.Opened >= count);

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "The condition never held.");
            await Task.Delay(20);
        }
    }
}
