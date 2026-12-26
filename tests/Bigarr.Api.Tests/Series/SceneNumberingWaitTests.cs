using System.Net;
using System.Net.Http.Json;
using Bigarr.Api.Features.Library;
using Bigarr.Api.Features.Search;
using Bigarr.Api.Features.Series;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Api.Infrastructure.Xem;
using Bigarr.Api.Tests.Auth;
using Bigarr.Api.Tests.Metadata;
using Bigarr.Api.Tests.Search;
using Bigarr.Domain.Tv;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Bigarr.Api.Tests.Import.ImportTestHelpers;

namespace Bigarr.Api.Tests.Series;

/// <summary>
/// Adding a show does not wait for TheXEM; whatever matches releases or files to its episodes does, and finds the rows an
/// add that waited would have left. The fixture catalogue in shadow mode, TheXEM's recorded answers held until told.
/// </summary>
public sealed class SceneNumberingWaitTests
{
    private const int BreakingBad = SeriesSearchTests.BreakingBad;
    private const int Frieren = SeriesSearchTests.Frieren;

    [Fact]
    public async Task An_add_answers_at_once_and_its_search_waits_for_the_numbering_while_others_go_on()
    {
        var xem = new HeldXem();
        using var app = new App(xem);
        var client = await ClientAsync(app);
        await SeriesSetup.MockIndexerAsync(client);
        xem.Listed = [Frieren];
        await app.Services.GetRequiredService<XemMappedIds>().GetAsync(xem, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, TimeSpan.FromHours(24), default);

        // Not on TheXEM's list: numbered (to nothing) within the add, as ever.
        var other = await SeriesSetup.AddAsync(client, BreakingBad);
        Assert.Equal(SeriesEndpointsTests.Now.UtcDateTime, (await StoredAsync(app, other.Id)).SceneNumberingRefreshedAt);

        var show = await SeriesSetup.AddAsync(client, Frieren);
        Assert.Equal(SceneNumberingWait.Asked, (await StoredAsync(app, show.Id)).SceneNumberingRefreshedAt);
        var first = new SeriesSearchRequest(show.Versions.Single().Id, null, SearchTrigger.Added);
        var second = new SeriesSearchRequest(other.Versions.Single().Id, null, SearchTrigger.Added);
        var queue = app.Services.GetRequiredService<SeriesSearchQueue>();
        Assert.True(queue.TryEnqueue(first));
        Assert.True(queue.TryEnqueue(second));
        var interactive = client.GetAsync($"/api/v1/series/{show.Id}/search?season=2");

        await UntilAsync(() => !queue.IsPending(second), "the search of the other show");
        Assert.True(queue.IsPending(first));
        Assert.False(interactive.IsCompleted);
        Assert.Empty(await PicksAsync(app, show.Id));

        xem.Answer.SetResult();
        Assert.Equal(HttpStatusCode.OK, (await interactive).StatusCode);
        await UntilAsync(() => !queue.IsPending(first), "the search of the new show");
        Assert.NotEmpty(await PicksAsync(app, show.Id));
        await AssertNumberedAsync(app, show.Id);
        Assert.Equal(1, xem.MappingRequests);
    }

    [Fact]
    public async Task A_failure_leaves_the_show_never_read_and_lets_its_search_go()
    {
        var xem = new HeldXem();
        using var app = new App(xem);
        var client = await ClientAsync(app);
        await SeriesSetup.MockIndexerAsync(client);
        var show = await SeriesSetup.AddAsync(client, Frieren);
        var queue = app.Services.GetRequiredService<SeriesSearchQueue>();
        var search = new SeriesSearchRequest(show.Versions.Single().Id, null, SearchTrigger.Added);
        queue.TryEnqueue(search);

        xem.Answer.SetException(new HttpRequestException("Connection refused"));
        await UntilAsync(() => !queue.IsPending(search), "the search");

        var stored = await StoredAsync(app, show.Id);
        Assert.Null(stored.SceneNumberingRefreshedAt);
        Assert.False(stored.UseSceneNumbering);
        Assert.NotEmpty(await PicksAsync(app, show.Id));
    }

    [Fact]
    public async Task The_feed_and_a_scan_do_not_use_a_show_before_its_numbering_is_known()
    {
        var xem = new HeldXem();
        using var app = new App(xem);
        var client = await ClientAsync(app);
        await SeriesSetup.MockIndexerAsync(client);
        var show = await SeriesSetup.AddAsync(client, BreakingBad);
        const string Release = "Breaking.Bad.S05.1080p.BluRay.x264-ROVERS";

        Assert.Null((await FeedAsync(client)).Single(r => r.Title == Release).Series);

        using var scope = app.Services.CreateScope();
        var root = (await scope.ServiceProvider.GetRequiredService<BigarrDbContext>().RootFolders.SingleAsync()).Path;
        Directory.CreateDirectory(Path.Combine(root, show.Versions.Single().FolderName));
        var scan = scope.ServiceProvider.GetRequiredService<SeriesLibraryScanner>().ScanSeriesAsync(show.Id, new ScanProgress(1), default);
        await Task.Delay(200);
        Assert.False(scan.IsCompleted);

        xem.Answer.SetResult();
        await scan.WaitAsync(ImportTimeout);
        Assert.Equal(show.Id, (await FeedAsync(client)).Single(r => r.Title == Release).Series!.Id);
    }

    [Fact]
    public async Task A_show_deleted_while_it_waits_is_forgotten()
    {
        var xem = new HeldXem();
        using var app = new App(xem);
        var client = await ClientAsync(app);
        var show = await SeriesSetup.AddAsync(client, Frieren);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/v1/series/{show.Id}")).StatusCode);

        // Added again at once: its own wait, its own numbers.
        var again = await SeriesSetup.AddAsync(client, Frieren);
        xem.Answer.SetResult();
        var wait = app.Services.GetRequiredService<SceneNumberingWait>();
        await UntilAsync(() => !wait.IsWaiting(show.Id) && !wait.IsWaiting(again.Id), "both waits");
        await AssertNumberedAsync(app, again.Id);
        Assert.Equal(again.Id, Assert.Single((await client.GetFromJsonAsync<List<SeriesSummary>>("/api/v1/series", Json))!).Id);
    }

    [Fact]
    public async Task A_restart_asks_again_and_runs_the_search_that_waited()
    {
        var config = Directory.CreateTempSubdirectory("bigarr-xem-wait-").FullName;
        try
        {
            int seriesId;
            using (var app = new App(new HeldXem(), config))
            {
                var client = await ClientAsync(app);
                await SeriesSetup.MockIndexerAsync(client);
                var show = await SeriesSetup.AddAsync(client, Frieren);
                seriesId = show.Id;
                app.Services.GetRequiredService<SeriesSearchQueue>().TryEnqueue(new SeriesSearchRequest(show.Versions.Single().Id, null, SearchTrigger.Added));
                await WaitUntilAsync(async () => (await StoredAsync(app, seriesId)).SceneNumberingRefreshedAt > SceneNumberingWait.Asked ? "written" : null, "the waiting search written down");
            }

            var xem = new HeldXem();
            using var restarted = new App(xem, config);
            await ClientAsync(restarted);
            Assert.True(restarted.Services.GetRequiredService<SceneNumberingWait>().IsWaiting(seriesId));
            Assert.Empty(await PicksAsync(restarted, seriesId));

            xem.Answer.SetResult();
            await WaitUntilAsync(async () => (await PicksAsync(restarted, seriesId)).Count > 0 ? "searched" : null, "the search after the restart");
            await AssertNumberedAsync(restarted, seriesId);
        }
        finally
        {
            TryDelete(config);
        }
    }

    private static async Task AssertNumberedAsync(App app, int seriesId)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BigarrDbContext>();
        var episodes = await db.Episodes.AsNoTracking().Where(e => e.SeriesId == seriesId).OrderBy(e => e.Id).ToListAsync();
        var expected = episodes.Select(e => new Episode { SeasonNumber = e.SeasonNumber, EpisodeNumber = e.EpisodeNumber, Title = e.Title }).ToList();
        XemNumbering.Apply(expected, await XemFakes.RecordedClient().GetMappingsAsync(Frieren, default));
        Assert.Contains(expected, e => e.SceneSeasonNumber == 2);
        Assert.Equal(expected.Select(Scene), episodes.Select(Scene));
        var series = await StoredAsync(app, seriesId);
        Assert.True(series.UseSceneNumbering);
        Assert.Equal(SeriesEndpointsTests.Now.UtcDateTime, series.SceneNumberingRefreshedAt);

        static (int?, int?, int?, bool) Scene(Episode e) => (e.SceneSeasonNumber, e.SceneEpisodeNumber, e.SceneAbsoluteEpisodeNumber, e.UnverifiedSceneNumbering);
    }

    private static async Task<Bigarr.Domain.Tv.Series> StoredAsync(App app, int seriesId)
    {
        using var scope = app.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<BigarrDbContext>().Series.AsNoTracking().SingleAsync(s => s.Id == seriesId);
    }

    private static async Task<List<string>> PicksAsync(App app, int seriesId)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BigarrDbContext>();
        var tvdbId = await db.Series.Where(s => s.Id == seriesId).Select(s => s.TvdbId).SingleAsync();
        return await db.SeriesShadowPicks.Where(p => p.TvdbId == tvdbId).Select(p => p.ReleaseTitle).ToListAsync();
    }

    private static async Task<List<RssReleaseResponse>> FeedAsync(HttpClient client)
    {
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/v1/rss/sync", null)).StatusCode);
        return (await client.GetFromJsonAsync<List<RssReleaseResponse>>("/api/v1/rss/releases", Json))!;
    }

    private static Task UntilAsync(Func<bool> done, string what) => WaitUntilAsync(() => Task.FromResult(done() ? "done" : null), what);

    private sealed class App(HeldXem xem, string? config = null) : BigarrApiFactory(
        config,
        new Dictionary<string, string> { ["Bigarr:Shadow:Enabled"] = "true", ["Bigarr:Xem:Enabled"] = "true" },
        deleteOnDispose: config is null,
        time: new FixedTimeProvider(SeriesEndpointsTests.Now))
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services => services.AddSingleton<IXemClient>(xem));
        }
    }

    /// <summary>The recorded answers, each show's mapping held until <see cref="Answer"/> completes; the list of shows is unreadable unless given.</summary>
    private sealed class HeldXem : IXemClient
    {
        private readonly XemClient _recorded = XemFakes.RecordedClient();
        private int _mappingRequests;

        public TaskCompletionSource Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IReadOnlyList<int>? Listed { get; set; }

        public int MappingRequests => _mappingRequests;

        public Task<IReadOnlyList<int>> GetMappedTvdbIdsAsync(CancellationToken ct) =>
            Listed is { } listed ? Task.FromResult(listed) : throw new HttpRequestException("Connection refused");

        public async Task<IReadOnlyList<XemMapping>> GetMappingsAsync(int tvdbId, CancellationToken ct)
        {
            Interlocked.Increment(ref _mappingRequests);
            await Answer.Task.WaitAsync(ct);
            return await _recorded.GetMappingsAsync(tvdbId, ct);
        }

        public Task<IReadOnlyList<XemName>> GetNamesAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<XemName>>([]);
    }
}
