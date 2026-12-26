using System.Collections.Concurrent;
using System.Data.Common;
using System.Diagnostics;
using System.Text.Json;
using Bigarr.Api.Features.Downloads;
using Bigarr.Api.Infrastructure.Downloads.QBittorrent;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Api.Tests.Auth;
using Bigarr.Domain.Acquisition;
using Bigarr.Domain.Downloads;
using Bigarr.Domain.History;
using Bigarr.Domain.Library;
using Bigarr.Domain.Tags;
using Bigarr.Domain.Tv;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Bigarr.Api.Tests.Downloads;

/// <summary>What a poll reads to tell which downloads it knows, and which episodes and shows they are for.</summary>
public sealed class QueuePollReadsTests : IDisposable
{
    private readonly ScriptedClients _clients = new();
    private readonly BeforeShowsRead _gate = new();
    private readonly ScriptedFactory _app;

    public QueuePollReadsTests() => _app = new ScriptedFactory(_clients, _gate);

    public void Dispose() => _app.Dispose();

    [Theory]
    [InlineData(GrabState.Imported)]
    [InlineData(GrabState.Ignored)]
    [InlineData(GrabState.Removed)]
    public async Task A_download_of_a_past_grab_stays_hidden_whatever_the_case_of_its_id(GrabState past)
    {
        var client = await AddClientAsync("one");
        await AddGrabAsync(client, "ABCDEF01", past, DateTime.UtcNow.AddYears(-3));
        await AddGrabAsync(client, "aBcDeF02", past, DateTime.UtcNow.AddYears(-3));
        await AddGrabAsync(client, "abcdef03", past, DateTime.UtcNow.AddYears(-3));
        _clients.Items["one"] = [Item("abcdef01"), Item("abcdef02"), Item("ABCDEF03"), Item("abcdef04")];

        Assert.Equal("abcdef04", Assert.Single((await PollAsync()).Items).DownloadId);

        // Complete, they are not adopted a second time either; the one nobody grabbed is.
        _clients.Items["one"] = [.. _clients.Items["one"].Select(i => Item(i.DownloadId, DownloadItemStatus.Completed))];
        Assert.Equal("abcdef04", Assert.Single((await PollAsync()).Items).DownloadId);
        await PollAsync();
        Assert.Equal(["ABCDEF01", "aBcDeF02", "abcdef03", "abcdef04"], await ReadAsync(db => db.Grabs.OrderBy(g => g.Id).Select(g => g.DownloadId!).ToListAsync()));
    }

    [Fact]
    public async Task A_download_followed_in_one_client_shows_as_unknown_in_the_other()
    {
        var first = await AddClientAsync("one");
        var second = await AddClientAsync("two");
        await AddGrabAsync(first, "AA01", GrabState.Downloading, DateTime.UtcNow);
        _clients.Items["one"] = [Item("aa01")];
        _clients.Items["two"] = [Item("aa01"), Item("aa02")];

        var items = (await PollAsync()).Items;
        Assert.Equal([(first, "AA01", true), (second, "aa01", false), (second, "aa02", false)], items.Select(i => (i.DownloadClientId, i.DownloadId, i.Tracked)).OrderBy(i => i.DownloadClientId).ThenBy(i => i.DownloadId));

        // Both complete: the second client's copy has a grab already, only the stranger is adopted.
        _clients.Items["two"] = [Item("aa01", DownloadItemStatus.Completed), Item("aa02", DownloadItemStatus.Completed)];
        await PollAsync();
        Assert.Equal(["AA01", "aa02"], await ReadAsync(db => db.Grabs.OrderBy(g => g.Id).Select(g => g.DownloadId!).ToListAsync()));
    }

    [Fact]
    public async Task A_failed_pack_for_two_versions_records_each_episode_under_its_own_version()
    {
        var client = await AddClientAsync("one");
        var (_, targets) = await AddShowAsync("Two Versions", "1080p", "4k");
        await AddGrabAsync(client, "bb01", GrabState.Downloading, DateTime.UtcNow, targets);
        _clients.Items["one"] = [Item("bb01")];

        var row = Assert.Single((await PollAsync()).Items);
        Assert.Equal(("Two Versions", "1080p"), (row.SeriesTitle, row.VersionName));
        Assert.Equal([1, 1, 2, 2], row.Episodes!.Select(e => e.EpisodeNumber));

        _clients.Items["one"] = [Item("bb01", DownloadItemStatus.Failed)];
        Assert.Equal(GrabState.DownloadFailed, Assert.Single((await PollAsync()).Items).State);

        var lines = await ReadAsync(db => db.History.Where(h => h.EventType == HistoryEventType.DownloadFailed).OrderBy(h => h.Id).ToListAsync());
        Assert.Equal(targets, lines.Select(l => l.TargetId!.Value));
        Assert.Equal(["1080p", "1080p", "4k", "4k"], lines.Select(l => l.VersionName));
        Assert.All(lines, l => Assert.Equal("Two Versions", l.SeriesTitle));

        var stored = Assert.Single(await ReadAsync(db => db.Outbox.Where(e => e.Type == "episodeDownloadFailed").ToListAsync()));
        var version = JsonDocument.Parse(stored.Payload).RootElement.GetProperty("version");
        Assert.Equal("1080p", version.GetProperty("name").GetString());
        Assert.False(string.IsNullOrEmpty(version.GetProperty("qualityProfile").GetString()));
        Assert.Equal("/data/tv/Two Versions 1080p", version.GetProperty("folder").GetString());
        Assert.Equal(["a Two Versions 1080p", "b Two Versions 1080p"], version.GetProperty("tags").EnumerateArray().Select(t => t.GetProperty("label").GetString()));
    }

    [Fact]
    public async Task A_show_deleted_during_a_poll_leaves_its_download_without_episodes()
    {
        var client = await AddClientAsync("one");
        var (gone, goneTargets) = await AddShowAsync("Gone", "1080p");
        var (_, keptTargets) = await AddShowAsync("Kept", "1080p");
        await AddGrabAsync(client, "cc01", GrabState.Downloading, DateTime.UtcNow, goneTargets);
        await AddGrabAsync(client, "cc02", GrabState.Downloading, DateTime.UtcNow, keptTargets);
        _clients.Items["one"] = [Item("cc01"), Item("cc02")];

        _gate.Action = () => ReadAsync(db => db.Series.Where(s => s.Id == gone).ExecuteDeleteAsync());
        var items = (await PollAsync()).Items.OrderBy(i => i.DownloadId).ToList();
        Assert.Null(_gate.Action);
        Assert.Equal([null, "Kept"], items.Select(i => i.SeriesTitle));
        Assert.Equal([0, 2], items.Select(i => i.Episodes!.Count));

        Assert.Equal([null, "Kept"], (await PollAsync()).Items.OrderBy(i => i.DownloadId).Select(i => i.SeriesTitle));
    }

    private async Task<QueueResponse> PollAsync()
    {
        await using var scope = _app.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<QueuePoller>().PollAsync(CancellationToken.None);
    }

    private async Task<T> ReadAsync<T>(Func<BigarrDbContext, Task<T>> read)
    {
        await using var scope = _app.Services.CreateAsyncScope();
        return await read(scope.ServiceProvider.GetRequiredService<BigarrDbContext>());
    }

    private Task<int> AddClientAsync(string name) => ReadAsync(async db =>
    {
        var client = new DownloadClient { Name = name, Host = name };
        db.DownloadClients.Add(client);
        await db.SaveChangesAsync();
        return client.Id;
    });

    private Task<int> AddGrabAsync(int clientId, string downloadId, GrabState state, DateTime at, params int[] targets) => ReadAsync(async db =>
    {
        var grab = new Grab { ReleaseTitle = $"Some.Show.S01.1080p.WEB-DL.x264-{downloadId}", DownloadId = downloadId, DownloadClientId = clientId, DownloadClientName = "client", GrabbedAt = at };
        foreach (var target in targets)
        {
            grab.Targets.Add(new GrabTarget { TargetId = target });
        }

        grab.TransitionTo(state);
        db.Grabs.Add(grab);
        await db.SaveChangesAsync();
        return grab.Id;
    });

    /// <summary>A show of two episodes, wanted by each of these versions; its targets go version by version.</summary>
    private Task<(int SeriesId, int[] Targets)> AddShowAsync(string title, params string[] versions) => ReadAsync(async db =>
    {
        var root = await db.RootFolders.FirstOrDefaultAsync() ?? new RootFolder { Path = "/data/tv", Kind = MediaKind.Series };
        var profile = await db.QualityProfiles.OrderBy(p => p.Id).FirstAsync();
        var series = new Bigarr.Domain.Tv.Series { Title = title, SortTitle = title, DefaultRootFolder = root };
        var season = new Season { Series = series, SeasonNumber = 1 };
        var episodes = new[] { 1, 2 }.Select(n => new Episode { Series = series, Season = season, SeasonNumber = 1, EpisodeNumber = n, Title = $"Episode {n}" }).ToList();
        var targets = new List<EpisodeTarget>();
        foreach (var name in versions)
        {
            var version = new SeriesVersion { Series = series, Name = name, IsDefault = targets.Count == 0, QualityProfile = profile, RootFolder = root, FolderName = $"{title} {name}" };
            version.Tags.Add(new Tag { Label = $"a {title} {name}" });
            version.Tags.Add(new Tag { Label = $"b {title} {name}" });
            foreach (var episode in episodes)
            {
                targets.Add(new EpisodeTarget { Version = version, Episode = episode });
                db.EpisodeTargets.Add(targets[^1]);
                await db.SaveChangesAsync();
            }
        }

        return (series.Id, targets.Select(t => t.Id).ToArray());
    });

    private static DownloadItem Item(string id, DownloadItemStatus status = DownloadItemStatus.Downloading) =>
        new(id, $"Some.Show.S01.1080p.WEB-DL.x264-{id}", 1000, 500, 0.5, status, null, 10, null, null, null, null, null, null, null, DownloadClient.DefaultCategory);

    /// <summary>The real app with every qBittorrent answered by the test.</summary>
    private sealed class ScriptedFactory(ScriptedClients clients, IInterceptor gate) : BigarrApiFactory(null, new Dictionary<string, string> { ["Bigarr:Downloads:SearchAfterFailure"] = "false" })
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services =>
            {
                services.Remove(services.Single(s => s.ServiceType == typeof(IDownloadClient) && s.ImplementationType == typeof(QBittorrentClient)));
                services.AddSingleton<IDownloadClient>(clients);
                services.ConfigureDbContext<BigarrDbContext>(options => options.AddInterceptors(gate));
            });
        }
    }

    private sealed class ScriptedClients : IDownloadClient
    {
        /// <summary>What each host lists.</summary>
        public ConcurrentDictionary<string, IReadOnlyList<DownloadItem>> Items { get; } = new();

        public DownloadClientImplementation Implementation => DownloadClientImplementation.QBittorrent;

        public Task<IReadOnlyList<DownloadItem>> GetItemsAsync(DownloadClient client, CancellationToken cancellationToken) => Task.FromResult(Items[client.Host!]);

        public Task<DownloadClientInfo> TestAsync(DownloadClient client, CancellationToken cancellationToken) => throw new UnreachableException();

        public Task<string> AddAsync(DownloadClient client, DownloadRequest request, CancellationToken cancellationToken) => throw new UnreachableException();

        public Task RemoveAsync(DownloadClient client, string downloadId, bool deleteFiles, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    /// <summary>Runs an action once, between a poll's read of its episodes and its read of their shows.</summary>
    private sealed class BeforeShowsRead : DbCommandInterceptor
    {
        public Func<Task>? Action { get; set; }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (Action is { } action && command.CommandText.Contains("FROM \"SeriesVersions\"", StringComparison.Ordinal))
            {
                Action = null;
                await action();
            }

            return result;
        }
    }
}
