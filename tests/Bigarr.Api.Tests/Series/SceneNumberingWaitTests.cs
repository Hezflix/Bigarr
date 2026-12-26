using System.Net;
using System.Net.Http.Json;
using Bigarr.Api.Features.Compat.Sonarr;
using Bigarr.Api.Features.Import;
using Bigarr.Api.Features.Library;
using Bigarr.Api.Features.Quality;
using Bigarr.Api.Features.Requests;
using Bigarr.Api.Features.Search;
using Bigarr.Api.Features.Series;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Api.Infrastructure.Xem;
using Bigarr.Api.Tests.Auth;
using Bigarr.Api.Tests.Compat;
using Bigarr.Api.Tests.Metadata;
using Bigarr.Api.Tests.Search;
using Bigarr.Domain.Library;
using Bigarr.Domain.Requests;
using Bigarr.Domain.Tv;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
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

    /// <summary>All is read, nothing of the show is saved: a caller gone by then leaves nothing but its request, to retry.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_caller_gone_before_the_show_is_saved_adds_nothing(bool sonarr)
    {
        var xem = new HeldXem();
        var save = new HeldSave();
        using var app = new App(xem, save: save);
        var add = await AdderAsync(app, sonarr);
        using var caller = new CancellationTokenSource();
        var adding = add(caller.Token);
        await ReachedAsync(save.Reached, adding);
        await caller.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => adding);
        await save.Cancelled.Task.WaitAsync(ImportTimeout);

        var client = await ClientAsync(app);
        var failed = sonarr ? null : await WaitUntilAsync(async () => await RequestAsync(app) is { Status: RequestStatus.Failed } r ? r : null, "the failed request");
        Assert.Empty((await client.GetFromJsonAsync<List<SeriesSummary>>("/api/v1/series", Json))!);
        Assert.Equal(0, xem.MappingRequests);

        // Asked again, it is added whole.
        xem.Answer.SetResult();
        var again = failed is null ? await add(default) : await client.PostAsync($"/api/v1/requests/{failed.Id}/retry", null);
        Assert.True(again.IsSuccessStatusCode, await again.Content.ReadAsStringAsync());
        await AssertCompleteAsync(app, sonarr);
    }

    /// <summary>The show is saved, the add gives TheXEM its moment: a caller gone now leaves all a caller who stayed gets.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_caller_gone_once_the_show_is_saved_leaves_it_complete(bool sonarr)
    {
        var xem = new HeldXem();
        using var app = new App(xem);
        var add = await AdderAsync(app, sonarr);
        using var caller = new CancellationTokenSource();
        var adding = add(caller.Token);
        await ReachedAsync(xem.MappingAsked, adding);
        await caller.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => adding);

        await Task.Delay(SceneNumberingWait.Grace * 2);
        xem.Answer.SetResult();
        await AssertCompleteAsync(app, sonarr);
    }

    /// <summary>
    /// "S2 - 05" is TVDB's S02E05 by TheXEM alone: read before its answer, both files would go elsewhere. The other name
    /// says what TVDB says.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Files_imported_by_hand_or_scanned_during_the_wait_get_the_episodes_of_the_numbering(bool answered)
    {
        const string Scene = "[SubsPlease] Sousou no Frieren S2 - 05 (1080p) [ABCD1234].mkv";
        const string Plain = "[SubsPlease] Sousou no Frieren - 06 (1080p) [ABCD1234].mkv";
        const string Downloaded = "[SubsPlease] Sousou no Frieren S2 - 03 (1080p) [ABCD1234].mkv";
        var downloads = Directory.CreateTempSubdirectory("bigarr-xem-download-").FullName;
        var xem = new HeldXem { Names = true };
        try
        {
            using var app = new App(xem, shadow: false);
            var client = await ClientAsync(app);
            Assert.True((await client.PostAsync($"/api/v1/system/tasks/{SceneMappingRefreshJob.JobName}/run", null)).IsSuccessStatusCode);
            if (answered)
            {
                xem.Answer.SetResult(); // the rows an add that waited leaves
            }

            var show = await SeriesSetup.AddAsync(client, Frieren);
            string folder;
            using (var scope = app.Services.CreateScope())
            {
                folder = Path.Combine((await scope.ServiceProvider.GetRequiredService<BigarrDbContext>().RootFolders.SingleAsync()).Path, show.Versions.Single().FolderName);
            }

            Directory.CreateDirectory(folder);
            await File.WriteAllBytesAsync(Path.Combine(folder, Scene), new byte[1024]);
            await File.WriteAllBytesAsync(Path.Combine(folder, Plain), new byte[1024]);
            await File.WriteAllBytesAsync(Path.Combine(downloads, Downloaded), new byte[2048]);

            var listing = client.GetFromJsonAsync<SeriesManualImportResponse>($"/api/v1/manualimport/series?path={Uri.EscapeDataString(downloads)}", Json);
            Assert.Equal(HttpStatusCode.Accepted, (await client.PostAsync($"/api/v1/series/{show.Id}/rescan", null)).StatusCode);
            if (!answered)
            {
                await Task.Delay(500);
                Assert.False(listing.IsCompleted);
                Assert.Empty(await FilesAsync(client, show.Id));
                xem.Answer.SetResult();
            }

            var file = Assert.Single((await listing.WaitAsync(ImportTimeout))!.Files);
            Assert.Equal((2, 3), Assert.Single(file.Episodes.Select(e => (e.SeasonNumber, e.EpisodeNumber))));
            var response = await client.PostAsJsonAsync("/api/v1/manualimport/series", new SeriesManualImportRequest([new SeriesManualImportItemRequest(file.Path, file.VersionId!.Value, [.. file.Episodes.Select(e => e.Id)])], TransferMode.Copy), Json);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var imported = Assert.Single((await response.Content.ReadFromJsonAsync<List<SeriesManualImportResultResponse>>(Json))!);
            Assert.True(imported.Imported, imported.Reason);

            var files = await WaitUntilAsync(async () => await FilesAsync(client, show.Id) is { Count: 3 } all ? all : null, "the three files");
            Assert.Equal(["S01E06", "S02E03", "S02E05"], files.Select(f => f.Episodes).Order(StringComparer.Ordinal));
            Assert.Equal(Scene, Path.GetFileName(files.Single(f => f.Episodes == "S02E05").RelativePath));
            Assert.Equal(Plain, Path.GetFileName(files.Single(f => f.Episodes == "S01E06").RelativePath));
        }
        finally
        {
            TryDelete(downloads);
        }
    }

    private static async Task<List<EpisodeFileResponse>> FilesAsync(HttpClient client, int seriesId) =>
        (await client.GetFromJsonAsync<SeriesFilesResponse>($"/api/v1/series/{seriesId}/files", Json))!.Files;

    /// <summary>The moment the test wants, or the answer of the add that never got there.</summary>
    private static async Task ReachedAsync(TaskCompletionSource moment, Task<HttpResponseMessage> adding)
    {
        if (await Task.WhenAny(moment.Task, adding).WaitAsync(ImportTimeout) == adding)
        {
            Assert.Fail(await (await adding).Content.ReadAsStringAsync());
        }
    }

    /// <summary>An add of Frieren with its search, as the add page or as Seerr sends it to a Sonarr.</summary>
    private static async Task<Func<CancellationToken, Task<HttpResponseMessage>>> AdderAsync(App app, bool sonarr)
    {
        var client = await ClientAsync(app);
        await SeriesSetup.MockIndexerAsync(client);
        var profile = (await client.GetFromJsonAsync<List<QualityProfileSummary>>("/api/v1/qualityprofiles", Json))!.Single(p => p.Name == QualitySeeder.SeriesHdProfileName).Id;
        var created = await client.PostAsJsonAsync("/api/v1/rootfolders", new AddRootFolderRequest(Directory.CreateTempSubdirectory("bigarr-xem-tv-").FullName, MediaKind.Series), Json);
        var root = (await created.Content.ReadFromJsonAsync<RootFolderResponse>(Json))!;
        if (!sonarr)
        {
            var body = new CreateRequestRequest(RequestMediaType.Series, null, TvdbId: Frieren, Add: new AdminAddRequest(profile, root.Id));
            return ct => client.PostAsJsonAsync("/api/v1/requests", body, Json, ct);
        }

        var (seerr, _) = await CompatTestHelpers.KeyClientAsync(app, client, "seerr-gone", "default");
        var add = new
        {
            tvdbId = Frieren,
            qualityProfileId = profile,
            rootFolderPath = root.Path,
            seasons = new[] { new { seasonNumber = 1, monitored = true }, new { seasonNumber = 2, monitored = true } },
            addOptions = new { searchForMissingEpisodes = true },
        };
        return ct => seerr.PostAsJsonAsync($"{SonarrCompat.RoutePrefix}/series", add, ct);
    }

    /// <summary>One show with its numbering, its event, its seasons and its first search; the request, if any, approved.</summary>
    private static async Task AssertCompleteAsync(App app, bool sonarr)
    {
        var id = await WaitUntilAsync(
            async () =>
            {
                using var scope = app.Services.CreateScope();
                var found = await scope.ServiceProvider.GetRequiredService<BigarrDbContext>().Series.Select(s => s.Id).ToListAsync();
                return found.Count == 1 ? found : null;
            },
            "the show");
        await WaitUntilAsync(async () => (await PicksAsync(app, id[0])).Count > 0 ? "searched" : null, "the first search");
        await AssertNumberedAsync(app, id[0]);
        using var read = app.Services.CreateScope();
        var db = read.ServiceProvider.GetRequiredService<BigarrDbContext>();
        Assert.Equal(1, await db.Outbox.CountAsync(e => e.Type == "seriesAdded"));
        Assert.Equal([1, 2], await db.SeriesVersionSeasons.Where(s => s.Monitored).Select(s => s.Season.SeasonNumber).Order().ToListAsync());
        if (!sonarr)
        {
            var request = await WaitUntilAsync(async () => await RequestAsync(app) is { SeriesId: not null } r ? r : null, "the request's show");
            Assert.Equal((RequestStatus.Approved, id[0]), (request.Status, request.SeriesId));
        }
    }

    private static async Task<MediaRequest?> RequestAsync(App app)
    {
        using var scope = app.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<BigarrDbContext>().MediaRequests.AsNoTracking().SingleOrDefaultAsync();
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

    private sealed class App(HeldXem xem, string? config = null, bool shadow = true, HeldSave? save = null) : BigarrApiFactory(
        config,
        new Dictionary<string, string> { ["Bigarr:Shadow:Enabled"] = shadow ? "true" : "false", ["Bigarr:Xem:Enabled"] = "true" },
        deleteOnDispose: config is null,
        time: new FixedTimeProvider(SeriesEndpointsTests.Now))
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<IXemClient>(xem);
                if (save is not null)
                {
                    services.ConfigureDbContext<BigarrDbContext>((_, options) => options.AddInterceptors(save));
                }
            });
        }
    }

    /// <summary>The first save of a new show, held until its caller goes; the next ones pass.</summary>
    private sealed class HeldSave : SaveChangesInterceptor
    {
        public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Cancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<Bigarr.Domain.Tv.Series>().Any(e => e.State == EntityState.Added) && Reached.TrySetResult())
            {
                try
                {
                    await Task.Delay(ImportTimeout, cancellationToken);
                }
                finally
                {
                    Cancelled.TrySetResult();
                }
            }

            return result;
        }
    }

    /// <summary>The recorded answers, each show's mapping held until <see cref="Answer"/> completes; the list of shows is unreadable unless given.</summary>
    private sealed class HeldXem : IXemClient
    {
        private readonly XemClient _recorded = XemFakes.RecordedClient();
        private int _mappingRequests;

        public TaskCompletionSource Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IReadOnlyList<int>? Listed { get; set; }

        public TaskCompletionSource MappingAsked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool Names { get; init; }

        public int MappingRequests => _mappingRequests;

        public Task<IReadOnlyList<int>> GetMappedTvdbIdsAsync(CancellationToken ct) =>
            Listed is { } listed ? Task.FromResult(listed) : throw new HttpRequestException("Connection refused");

        public async Task<IReadOnlyList<XemMapping>> GetMappingsAsync(int tvdbId, CancellationToken ct)
        {
            Interlocked.Increment(ref _mappingRequests);
            MappingAsked.TrySetResult();
            await Answer.Task.WaitAsync(ct);
            return await _recorded.GetMappingsAsync(tvdbId, ct);
        }

        public Task<IReadOnlyList<XemName>> GetNamesAsync(CancellationToken ct) => Names ? _recorded.GetNamesAsync(ct) : Task.FromResult<IReadOnlyList<XemName>>([]);
    }
}
