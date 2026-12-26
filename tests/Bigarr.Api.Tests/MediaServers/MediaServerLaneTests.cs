using System.Collections.Concurrent;
using Bigarr.Api.Infrastructure.Events;
using Bigarr.Api.Infrastructure.MediaServers;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Api.Tests.Auth;
using Bigarr.Domain.Events;
using Bigarr.Domain.Library;
using Bigarr.Domain.MediaServers;
using Bigarr.Domain.Tv;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Bigarr.Api.Tests.MediaServers;

/// <summary>Each media server is told in its own lane: one that hangs holds up only itself, and its own refreshes stay in order.</summary>
public sealed class MediaServerLaneTests(BigarrApiFactory factory) : IClassFixture<BigarrApiFactory>, IAsyncLifetime
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private readonly EventStream _stream = new();
    private readonly FakeServers _servers = new();
    private readonly EagerClock _clock = new();
    private MediaServerRefresher _refresher = null!;

    public async Task InitializeAsync()
    {
        await WithDbAsync(db => db.MediaServers.ExecuteDeleteAsync());
        _refresher = new MediaServerRefresher(_stream, factory.Services.GetRequiredService<IServiceScopeFactory>(), new MediaServerClients([_servers]), _clock, NullLogger<MediaServerRefresher>.Instance);
        await _refresher.StartAsync(CancellationToken.None);
    }

    public async Task DisposeAsync()
    {
        await _refresher.StopAsync(CancellationToken.None);
        _refresher.Dispose();
    }

    [Fact]
    public async Task A_server_that_hangs_does_not_delay_the_others()
    {
        await AddAsync("Hung", "Healthy");
        await ListeningAsync();
        var answer = _servers.Hold("Hung");

        Publish("/tv/A", "/tv/B", "/tv/C");
        await UntilAsync(() => _servers.Told("Healthy").Count == 3);
        await UntilAsync(() => _servers.Told("Hung").Count == 1);

        // Once it answers, it hears about the rest.
        answer.SetResult();
        await UntilAsync(() => _servers.Told("Hung").Count == 3);
        Assert.Equal(["/tv/A", "/tv/B", "/tv/C"], _servers.Told("Hung"));
        Assert.Equal(["/tv/A", "/tv/B", "/tv/C"], _servers.Told("Healthy"));
    }

    [Fact]
    public async Task One_server_is_told_once_per_change_in_order_and_one_at_a_time()
    {
        await AddAsync("One", "Two", "Three");
        await ListeningAsync();
        _servers.Latency = TimeSpan.FromMilliseconds(5);

        var folders = Enumerable.Range(1, 40).Select(i => $"/tv/{i:00}").ToArray();
        Publish(folders);

        foreach (var name in new[] { "One", "Two", "Three" })
        {
            await UntilAsync(() => _servers.Told(name).Count >= folders.Length);
            Assert.Equal(folders, _servers.Told(name));
            Assert.Equal(1, _servers.MostAtOnce(name));
        }
    }

    [Fact]
    public async Task A_refused_refresh_is_retried_on_the_same_delays_and_given_up_after_the_last()
    {
        await AddAsync("Refusing", "Healthy");
        await ListeningAsync();
        _servers.Refuse("Refusing", "/tv/A");
        _clock.Delays.Clear();

        Publish("/tv/A", "/tv/B");
        var attempts = MediaServerRefresher.RetryDelays.Length + 1;
        await UntilAsync(() => _servers.Told("Refusing").Count(p => p == "/tv/A") == attempts);
        Publish("/tv/C");
        await UntilAsync(() => _servers.Told("Refusing").Contains("/tv/C") && _servers.Told("Healthy").Contains("/tv/C"));

        Assert.Equal(attempts, _servers.Told("Refusing").Count(p => p == "/tv/A"));
        Assert.Single(_servers.Told("Refusing"), "/tv/B");
        Assert.Equal(["/tv/A", "/tv/B", "/tv/C"], _servers.Told("Healthy"));
        Assert.Equal(1, _servers.MostAtOnce("Refusing"));
        Assert.Equal(MediaServerRefresher.RetryDelays, _clock.Delays.Where(d => MediaServerRefresher.RetryDelays.Contains(d)));
    }

    [Theory]
    [InlineData("deleted")]
    [InlineData("disabled")]
    [InlineData("edited")]
    public async Task A_server_changed_while_its_lane_runs_counts_as_it_is_now(string change)
    {
        await AddAsync("Changing", "Healthy");
        await ListeningAsync();
        var answer = _servers.Hold("Changing");
        Publish("/tv/A", "/tv/B");
        await UntilAsync(() => _servers.Told("Changing").Count == 1 && _servers.Told("Healthy").Count == 2);

        await WithDbAsync(db =>
        {
            var row = db.MediaServers.Where(s => s.Name == "Changing");
            return change switch
            {
                "deleted" => row.ExecuteDeleteAsync(),
                "disabled" => row.ExecuteUpdateAsync(s => s.SetProperty(m => m.Enabled, false)),
                _ => row.ExecuteUpdateAsync(s => s.SetProperty(m => m.Url, "http://new")),
            };
        });
        answer.SetResult();
        Publish("/tv/C");
        await UntilAsync(() => _servers.Told("Healthy").Count == 3);

        if (change == "edited")
        {
            await UntilAsync(() => _servers.Told("Changing").Count == 3);
            Assert.Equal(["http://old", "http://new", "http://new"], _servers.Urls("Changing"));
        }
        else
        {
            // Nothing says a refresh was dropped, so this gives a wrong one the time to show.
            await Task.Delay(500);
            Assert.Equal(["/tv/A"], _servers.Told("Changing"));
        }
    }

    [Fact]
    public async Task Stopping_with_a_hung_server_and_refreshes_waiting_ends_cleanly()
    {
        await AddAsync("Hung", "Healthy");
        await ListeningAsync();
        _servers.Hold("Hung");
        Publish([.. Enumerable.Range(1, 200).Select(i => $"/tv/{i}")]);
        await UntilAsync(() => _servers.Told("Healthy").Count == 200 && _servers.Told("Hung").Count == 1);

        await _refresher.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.True(_refresher.ExecuteTask!.IsCompletedSuccessfully);
        Assert.Single(_servers.Told("Hung"));
    }

    private Task AddAsync(params string[] names) => WithDbAsync(async db =>
    {
        db.MediaServers.AddRange(names.Select(n => new MediaServer { Name = n, Kind = MediaServerKind.Jellyfin, Url = "http://old", Token = "t", CreatedAt = DateTime.UtcNow }));
        await db.SaveChangesAsync();
    });

    /// <summary>The refresher subscribes in the background and an event before that is lost: publishes until a server hears one.</summary>
    private Task ListeningAsync() => UntilAsync(() =>
    {
        Publish(FakeServers.Probe);
        return _servers.Listening;
    });

    private void Publish(params string[] folders)
    {
        var show = new SeriesRef(1, 81189, 1396, null, "Breaking Bad", 2008, SeriesType.Standard);
        var version = new SeriesVersionRef(2, "1080p", true, true, "HD", "/tv");
        foreach (var folder in folders)
        {
            var imported = new EpisodeFileImported(show, version, [new EpisodeRef(3, 1, 1, "Pilot")], new FileRef(4, folder + "/E1.mkv", "Bluray-1080p", 1), null, null, null, false, "Hardlinked");
            _stream.Publish(new ServerEvent(1, imported.Type, EventJson.Serialize(imported), DateTime.UtcNow));
        }
    }

    private async Task WithDbAsync(Func<BigarrDbContext, Task> act)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await act(scope.ServiceProvider.GetRequiredService<BigarrDbContext>());
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + Patience;
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "The condition never held.");
            await Task.Delay(20);
        }
    }

    /// <summary>Every wait is over at once; the delays asked for are kept.</summary>
    private sealed class EagerClock : TimeProvider
    {
        public ConcurrentQueue<TimeSpan> Delays { get; } = new();

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Delays.Enqueue(dueTime);
            return base.CreateTimer(callback, state, TimeSpan.FromMilliseconds(1), period);
        }
    }

    /// <summary>Plays every media server, told apart by name.</summary>
    private sealed class FakeServers : IMediaServerClient
    {
        public const string Probe = "/probe";

        private readonly Lock _lock = new();
        private readonly List<(string Name, string Url, string Path)> _told = [];
        private readonly Dictionary<string, int> _now = [];
        private readonly Dictionary<string, int> _most = [];
        private readonly ConcurrentDictionary<string, TaskCompletionSource> _held = new();
        private readonly ConcurrentDictionary<(string Name, string Path), bool> _refused = new();
        private volatile bool _listening;

        public bool Listening => _listening;

        public TimeSpan Latency { get; set; }

        public TaskCompletionSource Hold(string name) => _held[name] = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Refuse(string name, string path) => _refused[(name, path)] = true;

        public List<string> Told(string name) => Read(() => _told.Where(t => t.Name == name).Select(t => t.Path).ToList());

        public List<string> Urls(string name) => Read(() => _told.Where(t => t.Name == name).Select(t => t.Url).ToList());

        public int MostAtOnce(string name) => Read(() => _most[name]);

        public bool Handles(MediaServerKind kind) => true;

        public async Task NotifyAsync(MediaServer server, string path, MediaChange change, CancellationToken ct, MediaKind kind = MediaKind.Movies)
        {
            if (path == Probe)
            {
                _listening = true;
                return;
            }

            lock (_lock)
            {
                _told.Add((server.Name, server.Url, path));
                _now[server.Name] = _now.GetValueOrDefault(server.Name) + 1;
                _most[server.Name] = Math.Max(_most.GetValueOrDefault(server.Name), _now[server.Name]);
            }

            try
            {
                if (_held.TryGetValue(server.Name, out var held))
                {
                    await held.Task.WaitAsync(ct);
                }

                await Task.Delay(Latency, ct);
                if (_refused.ContainsKey((server.Name, path)))
                {
                    throw new MediaServerException("Refused.");
                }
            }
            finally
            {
                lock (_lock)
                {
                    _now[server.Name]--;
                }
            }
        }

        public Task<MediaServerInfo> TestAsync(MediaServer server, CancellationToken ct) => throw new NotSupportedException();

        public Task RefreshAllAsync(MediaServer server, CancellationToken ct) => throw new NotSupportedException();

        private T Read<T>(Func<T> read)
        {
            lock (_lock)
            {
                return read();
            }
        }
    }
}
