using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using Bigarr.Api.Features.Downloads;
using Bigarr.Api.Features.Search;
using Bigarr.Api.Features.Server.Tasks;
using Bigarr.Api.Infrastructure;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Api.Tests.Auth;
using Bigarr.Api.Tests.Search;
using Bigarr.Domain.Acquisition;
using Bigarr.Domain.Downloads;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static Bigarr.Api.Tests.Import.ImportTestHelpers;

namespace Bigarr.Api.Tests.Downloads;

/// <summary>
/// RSS and a search choose a release for the same film or episodes at the same moment, the client slow to answer: one
/// torrent is sent, one grab recorded, and the one that lost never touches the winner's torrent.
/// </summary>
public sealed class GrabRaceTests
{
    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public async Task Two_grabs_at_once_for_one_target_send_one_torrent(bool series, bool sameRelease)
    {
        var torrents = new SlowClient();
        using var factory = new SlowClientFactory(torrents);
        var client = await ClientAsync(factory);
        await AddMockClientAsync(client, "Slow");
        var first = series ? await PackAsync(client) : Release(await FilmAsync(client), "a");
        var second = sameRelease ? first : first with { Title = first.Title + "2", Guid = "b", InfoHash = Hash('b') };
        if (series && !sameRelease)
        {
            second = second with { EpisodeIds = [first.EpisodeIds![1]] }; // one episode of the pack
        }

        var rss = GrabAsync(factory, first, "rss");
        await torrents.WaitForAddsAsync(1);
        var search = GrabAsync(factory, second, "search:cutoffUnmet");
        await Task.WhenAny(torrents.WaitForAddsAsync(2), Task.Delay(700)); // the worst moment: both past their check
        torrents.Gate.SetResult();

        Assert.True((await rss).IsSuccess);
        Assert.Equal(409, (await search).Failure!.StatusCode);
        Assert.Equal([first.InfoHash], torrents.Added);
        Assert.Empty(torrents.Removed);
        Assert.Equal(first.InfoHash, Assert.Single(await GrabsAsync(factory)).DownloadId);
    }

    [Fact]
    public async Task Another_version_does_not_wait_and_can_take_the_same_release()
    {
        var torrents = new SlowClient();
        using var factory = new SlowClientFactory(torrents);
        var client = await ClientAsync(factory);
        await AddMockClientAsync(client, "Slow");
        var (hd, _) = await ProfilesAsync(client);
        var movie = await FilmAsync(client);
        var other = await AddVersionAsync(client, movie.Id, new Bigarr.Api.Features.Movies.AddVersionRequest("other", Bigarr.Domain.Movies.VersionMode.Managed, hd));

        var one = GrabAsync(factory, Release(movie, "a"), "rss");
        var two = GrabAsync(factory, Release(movie, "a") with { VersionId = other.Id }, "search:cutoffUnmet");
        await torrents.WaitForAddsAsync(2);
        torrents.Gate.SetResult();

        Assert.True((await one).IsSuccess);
        Assert.True((await two).IsSuccess);
        Assert.Empty(torrents.Removed);
        Assert.Equal(2, (await GrabsAsync(factory)).Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_choice_made_before_a_grab_that_is_already_over_is_refused(bool series)
    {
        var torrents = new SlowClient();
        torrents.Gate.SetResult();
        using var factory = new SlowClientFactory(torrents);
        var client = await ClientAsync(factory);
        await AddMockClientAsync(client, "Quick");
        var request = series ? await PackAsync(client) : Release(await FilmAsync(client), "a");

        // The search read the film, RSS grabbed it, its import ended: no active grab is left to stop the search.
        var readAt = DateTime.UtcNow;
        await Task.Delay(20);
        Assert.True((await GrabAsync(factory, request, "rss")).IsSuccess);
        using (var scope = factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<BigarrDbContext>().GrabTargets.ExecuteUpdateAsync(s => s.SetProperty(t => t.Active, false));
        }

        var other = request with { Title = request.Title + "2", Guid = "b", InfoHash = Hash('b') };
        Assert.Equal(409, (await GrabAsync(factory, other, "search:cutoffUnmet", readAt)).Failure!.StatusCode);
        Assert.Single(torrents.Added);

        // Chosen knowing it, or by the user: an upgrade like any other.
        Assert.True((await GrabAsync(factory, other, "search:cutoffUnmet", DateTime.UtcNow.AddMilliseconds(1))).IsSuccess);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task In_shadow_mode_two_choices_at_once_make_one_pick(bool series)
    {
        var torrents = new SlowClient();
        using var factory = new SlowClientFactory(torrents, shadow: true);
        var client = await ClientAsync(factory);
        var first = series ? await PackAsync(client) : Release(await FilmAsync(client), "a");
        var second = first with { Title = first.Title + "2", Guid = "b", InfoHash = Hash('b') };
        var readAt = DateTime.UtcNow;
        await Task.Delay(20);

        var results = await Task.WhenAll(GrabAsync(factory, first, "rss", readAt), GrabAsync(factory, second, "search:cutoffUnmet", readAt));

        Assert.Single(results, r => r.IsSuccess && r.Value!.Shadow);
        Assert.Equal(409, Assert.Single(results, r => !r.IsSuccess).Failure!.StatusCode);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BigarrDbContext>();
        Assert.Equal(1, series ? await db.SeriesShadowPicks.CountAsync() : await db.ShadowPicks.CountAsync());
        Assert.Empty(torrents.Added);
    }

    [Fact]
    public async Task The_rss_pass_beside_the_hourly_search_grabs_each_film_and_episode_once()
    {
        var torrents = new SlowClient();
        using var factory = new SlowClientFactory(torrents);
        var client = await ClientAsync(factory);
        await AddMockClientAsync(client, "Slow");
        await AddMockIndexerAsync(client, "Mock race");
        await FilmAsync(client);
        await SeriesSetup.AddAsync(client, SeriesSearchTests.BreakingBad);

        var rss = RunAsync(client, RssSyncJob.JobName);
        var search = RunAsync(client, CutoffUnmetSearchJob.JobName);
        await torrents.WaitForAddsAsync(1);
        await Task.Delay(1500); // both reach the film
        torrents.Gate.SetResult();
        Assert.True((await rss).Success);
        Assert.True((await search).Success);

        Assert.Empty(torrents.Removed);
        Assert.Equal(torrents.Added.Count, torrents.Added.Distinct().Count());
        var grabs = await GrabsAsync(factory);
        Assert.Equal(torrents.Added.Order(), grabs.Select(g => g.DownloadId!).Order());
        var targets = grabs.SelectMany(g => g.Targets.Select(t => t.TargetId)).ToList();
        Assert.Equal(targets.Count, targets.Distinct().Count());
        Assert.True(targets.Count > 13, "the film and the episodes of the show were taken");
    }

    private static async Task<TaskRunResponse> RunAsync(HttpClient client, string job)
    {
        var run = await client.PostAsync($"/api/v1/system/tasks/{job}/run", null);
        Assert.Equal(HttpStatusCode.OK, run.StatusCode);
        return (await run.Content.ReadFromJsonAsync<TaskRunResponse>(Json))!;
    }

    private static async Task<Bigarr.Api.Features.Movies.MovieResponse> FilmAsync(HttpClient client)
    {
        var (hd, _) = await ProfilesAsync(client);
        var root = await AddRootAsync(client, Directory.CreateTempSubdirectory("bigarr-grab-race-").FullName);
        return await AddMovieAsync(client, 603, hd, root.Id);
    }

    private static async Task<GrabRequest> PackAsync(HttpClient client)
    {
        var show = await SeriesSetup.AddAsync(client, SeriesSearchTests.BreakingBad);
        List<int> episodes = [(await SeriesSetup.EpisodeAsync(client, show.Id, 1, 1)).Id, (await SeriesSetup.EpisodeAsync(client, show.Id, 1, 2)).Id];
        return new GrabRequest(show.Versions.Single().Id, 0, "a", "Breaking.Bad.S01.1080p.BluRay.x264-GRP", InfoHash: Hash('a'), Size: 1, EpisodeIds: episodes);
    }

    private static GrabRequest Release(Bigarr.Api.Features.Movies.MovieResponse movie, string guid) =>
        new(movie.Versions.First().Id, 0, guid, "The.Matrix.1999.1080p.BluRay.x264-GRP", InfoHash: Hash('a'), Size: 1);

    private static string Hash(char c) => new(c, 40);

    private static async Task<Result<GrabResponse>> GrabAsync(BigarrApiFactory factory, GrabRequest request, string trigger, DateTime? decidedAt = null)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<GrabService>().GrabAsync(request, trigger, CancellationToken.None, decidedAt);
    }

    private static async Task<List<Grab>> GrabsAsync(BigarrApiFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<BigarrDbContext>().Grabs.AsNoTracking().Include(g => g.Targets).ToListAsync();
    }

    private sealed class SlowClientFactory(SlowClient torrents, bool shadow = false)
        : BigarrApiFactory(null, new Dictionary<string, string> { ["Bigarr:Shadow:Enabled"] = shadow ? "true" : "false" })
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IDownloadClient>();
                services.AddSingleton<IDownloadClient>(torrents);
            });
        }
    }

    /// <summary>Takes any torrent, a known one too (as qBittorrent does for a magnet), and answers once the gate opens.</summary>
    private sealed class SlowClient : IDownloadClient
    {
        private int _asked;

        public TaskCompletionSource Gate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ConcurrentQueue<string> Added { get; } = new();

        public ConcurrentQueue<string> Removed { get; } = new();

        public DownloadClientImplementation Implementation => DownloadClientImplementation.Mock;

        public Task<DownloadClientInfo> TestAsync(DownloadClient client, CancellationToken cancellationToken) =>
            Task.FromResult(new DownloadClientInfo("slow", null, client.Category, false));

        public async Task<string> AddAsync(DownloadClient client, DownloadRequest request, CancellationToken cancellationToken)
        {
            Added.Enqueue(request.InfoHash!);
            Interlocked.Increment(ref _asked);
            await Gate.Task.WaitAsync(cancellationToken);
            return request.InfoHash!;
        }

        public Task<IReadOnlyList<DownloadItem>> GetItemsAsync(DownloadClient client, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<DownloadItem>>([]);

        public Task RemoveAsync(DownloadClient client, string downloadId, bool deleteFiles, CancellationToken cancellationToken)
        {
            Removed.Enqueue(downloadId);
            return Task.CompletedTask;
        }

        public async Task WaitForAddsAsync(int count)
        {
            var deadline = DateTime.UtcNow.AddSeconds(20);
            while (Volatile.Read(ref _asked) < count && DateTime.UtcNow < deadline)
            {
                await Task.Delay(20);
            }
        }
    }
}
