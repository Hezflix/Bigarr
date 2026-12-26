using System.Collections.Concurrent;
using System.Diagnostics;
using Bigarr.Api.Features.Downloads;
using Bigarr.Api.Infrastructure.Downloads.QBittorrent;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Api.Tests.Auth;
using Bigarr.Domain.Acquisition;
using Bigarr.Domain.Downloads;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Bigarr.Api.Tests.Downloads;

/// <summary>A download client that is slow or hangs: the others go on, and its own downloads wait untouched.</summary>
public sealed class SlowClientTests : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private readonly ScriptedClients _clients = new();
    private readonly ScriptedFactory _app;

    public SlowClientTests() => _app = new ScriptedFactory(_clients);

    public void Dispose() => _app.Dispose();

    [Fact]
    public async Task Clients_are_asked_side_by_side_and_their_answers_used_in_order_of_priority()
    {
        var added = DateTimeOffset.UtcNow;
        await AddClientAsync("first", 1);
        await AddClientAsync("second", 2);
        var secondAsked = new TaskCompletionSource();
        _clients.Answers["first"] = async ct =>
        {
            await secondAsked.Task.WaitAsync(Patience, ct);
            return [Item("a", added)];
        };
        _clients.Answers["second"] = _ =>
        {
            secondAsked.SetResult();
            return Task.FromResult<IReadOnlyList<DownloadItem>>([Item("b", added)]);
        };

        var queue = await PollAsync();

        Assert.Equal(["a", "b"], queue.Items.Select(i => i.DownloadId));
        Assert.All(queue.Clients, c => Assert.True(c.Healthy));
    }

    [Fact]
    public async Task A_client_that_keeps_hanging_is_waited_for_less_and_its_downloads_stay_as_they_were()
    {
        var hung = await AddClientAsync("hung", 1);
        var healthy = await AddClientAsync("healthy", 2);
        await AddGrabAsync(hung, "a");
        await AddGrabAsync(healthy, "b");
        _clients.Answers["hung"] = Listing("a");
        _clients.Answers["healthy"] = Listing("b");
        await PollAsync();

        // It hangs until its request gives up by itself, as an HTTP timeout does.
        _clients.Answers["hung"] = async ct =>
        {
            await Task.Delay(TimeSpan.FromSeconds(1.2), ct);
            throw new DownloadClientException(DownloadClientFailureKind.Unreachable, "timed out");
        };
        await PollAsync();

        // From then on the request is cut short; more polls than it takes to call an absent download removed.
        var cut = 0;
        _clients.Answers["hung"] = async ct =>
        {
            try
            {
                await Task.Delay(Timeout.Infinite, ct);
            }
            catch (OperationCanceledException)
            {
                cut++;
                throw;
            }

            return [];
        };
        for (var poll = 1; poll <= 4; poll++)
        {
            var queue = await PollAsync().WaitAsync(Patience);
            Assert.Equal(poll, cut);
            var row = queue.Items.Single(i => i.DownloadId == "a");
            Assert.Equal((GrabState.Downloading, DownloadItemStatus.Unknown), (row.State, row.Status));
            Assert.Equal("Download client unreachable", Assert.Single(row.StatusMessages).Title);
            Assert.Equal(DownloadItemStatus.Downloading, queue.Items.Single(i => i.DownloadId == "b").Status);
            Assert.False(queue.Clients.Single(c => c.DownloadClientId == hung).Healthy);
            Assert.True(queue.Clients.Single(c => c.DownloadClientId == healthy).Healthy);
        }

        await using (var scope = _app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BigarrDbContext>();
            Assert.All(await db.Grabs.AsNoTracking().ToListAsync(), g => Assert.Equal(GrabState.Downloading, g.State));
            Assert.Empty(await db.History.AsNoTracking().ToListAsync());
            Assert.Empty(await db.Blocklist.AsNoTracking().ToListAsync());
        }

        // Back again: followed like before, with no missed poll held against it.
        _clients.Answers["hung"] = Listing();
        var back = await PollAsync();
        Assert.Contains("(1/3)", Assert.Single(back.Items.Single(i => i.DownloadId == "a").StatusMessages).Messages[0]);
        Assert.Equal(0, State.Hangs("http://hung:8080"));
    }

    [Fact]
    public async Task A_slow_client_that_answers_always_gets_the_time_it_needs()
    {
        await AddClientAsync("slow", 1);
        _clients.Answers["slow"] = SlowListing("a");

        for (var poll = 0; poll < 3; poll++)
        {
            Assert.Single((await PollAsync()).Items);
        }

        // Nor is it shut out once it hung: the full time comes round again.
        for (var hangs = 0; hangs < QueuePoller.FullTimeEvery - 1; hangs++)
        {
            State.CountHang("http://slow:8080");
        }

        Assert.Empty((await PollAsync()).Items);
        Assert.Single((await PollAsync()).Items);
        Assert.Single((await PollAsync()).Items);
    }

    [Fact]
    public async Task A_client_that_refuses_at_once_is_not_taken_for_a_hung_one()
    {
        await AddClientAsync("down", 1);
        _clients.Answers["down"] = _ => throw new DownloadClientException(DownloadClientFailureKind.Unreachable, "refused");
        Assert.False(Assert.Single((await PollAsync()).Clients).Healthy);

        _clients.Answers["down"] = SlowListing("a");
        Assert.Single((await PollAsync()).Items);
    }

    [Fact]
    public async Task Clients_on_one_server_are_asked_in_turn()
    {
        await AddClientAsync("films", 1, host: "shared");
        await AddClientAsync("shows", 2, host: "shared");
        int asking = 0, most = 0;
        _clients.Answers["shared"] = async ct =>
        {
            most = Math.Max(most, Interlocked.Increment(ref asking));
            await Task.Delay(50, ct);
            Interlocked.Decrement(ref asking);
            return [];
        };

        Assert.Equal(2, (await PollAsync()).Clients.Count);
        Assert.Equal(1, most);
    }

    [Fact]
    public async Task Stopping_a_poll_stops_every_request_and_lets_the_next_poll_in()
    {
        await AddClientAsync("one", 1);
        await AddClientAsync("two", 2);
        using var stop = new CancellationTokenSource();
        var asked = new CountdownEvent(2);
        var stopped = 0;
        _clients.Answers["one"] = _clients.Answers["two"] = async ct =>
        {
            asked.Signal();
            try
            {
                await Task.Delay(Timeout.Infinite, ct);
            }
            finally
            {
                Interlocked.Increment(ref stopped);
            }

            return [];
        };

        var poll = PollAsync(stop.Token);
        Assert.True(await Task.Run(() => asked.Wait(Patience)));
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => poll.WaitAsync(Patience));

        Assert.Equal(2, stopped);
        Assert.Equal(0, State.Hangs("http://one:8080"));
        _clients.Answers["one"] = _clients.Answers["two"] = Listing();
        Assert.All((await PollAsync().WaitAsync(Patience)).Clients, c => Assert.True(c.Healthy));
    }

    [Fact]
    public async Task A_grab_made_and_a_client_deleted_during_a_poll_lose_no_download()
    {
        var kept = await AddClientAsync("kept", 1);
        var deleted = await AddClientAsync("deleted", 2);
        await AddGrabAsync(deleted, "a");
        var asked = new TaskCompletionSource();
        var answer = new TaskCompletionSource();
        _clients.Answers["kept"] = Listing();
        _clients.Answers["deleted"] = async ct =>
        {
            asked.SetResult();
            await answer.Task.WaitAsync(Patience, ct);
            return [Item("a")];
        };

        var poll = PollAsync();
        await asked.Task.WaitAsync(Patience);
        await AddGrabAsync(kept, "b");
        await using (var scope = _app.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<BigarrDbContext>().DownloadClients.Where(c => c.Id == deleted).ExecuteDeleteAsync();
        }

        answer.SetResult();
        var during = await poll;
        Assert.Equal("Waiting for the download client", Assert.Single(during.Items.Single(i => i.DownloadId == "b").StatusMessages).Title);

        _clients.Answers["kept"] = Listing("b");
        var after = await PollAsync();
        Assert.Equal("Download client unavailable", Assert.Single(after.Items.Single(i => i.DownloadId == "a").StatusMessages).Title);
        Assert.Equal(GrabState.Downloading, after.Items.Single(i => i.DownloadId == "b").State);
    }

    private QueueState State => _app.Services.GetRequiredService<QueueState>();

    private async Task<QueueResponse> PollAsync(CancellationToken ct = default)
    {
        await using var scope = _app.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<QueuePoller>().PollAsync(ct);
    }

    private async Task<int> AddClientAsync(string name, int priority, string? host = null)
    {
        await using var scope = _app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BigarrDbContext>();
        var client = new DownloadClient { Name = name, Host = host ?? name, Priority = priority };
        db.DownloadClients.Add(client);
        await db.SaveChangesAsync();
        return client.Id;
    }

    private async Task AddGrabAsync(int clientId, string downloadId)
    {
        await using var scope = _app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BigarrDbContext>();
        db.Grabs.Add(new Grab { ReleaseTitle = downloadId, DownloadId = downloadId, DownloadClientId = clientId, DownloadClientName = "client", GrabbedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();
    }

    private static Func<CancellationToken, Task<IReadOnlyList<DownloadItem>>> Listing(params string[] ids) =>
        _ => Task.FromResult<IReadOnlyList<DownloadItem>>([.. ids.Select(id => Item(id))]);

    /// <summary>Longer than the second a hung client gets in these tests.</summary>
    private static Func<CancellationToken, Task<IReadOnlyList<DownloadItem>>> SlowListing(string id) => async ct =>
    {
        await Task.Delay(TimeSpan.FromSeconds(1.5), ct);
        return [Item(id)];
    };

    private static DownloadItem Item(string id, DateTimeOffset? added = null) =>
        new(id, $"Some.Film.2020.1080p.WEB-DL.x264-{id}", 1000, 500, 0.5, DownloadItemStatus.Downloading, null, 10, null, null, null, null, null, added, null, DownloadClient.DefaultCategory);

    /// <summary>The real app with every qBittorrent answered by the test.</summary>
    private sealed class ScriptedFactory(ScriptedClients clients) : BigarrApiFactory(null, new Dictionary<string, string> { ["Bigarr:Downloads:HungClientSeconds"] = "1" })
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services =>
            {
                services.Remove(services.Single(s => s.ServiceType == typeof(IDownloadClient) && s.ImplementationType == typeof(QBittorrentClient)));
                services.AddSingleton<IDownloadClient>(clients);
            });
        }
    }

    private sealed class ScriptedClients : IDownloadClient
    {
        /// <summary>What each host answers.</summary>
        public ConcurrentDictionary<string, Func<CancellationToken, Task<IReadOnlyList<DownloadItem>>>> Answers { get; } = new();

        public DownloadClientImplementation Implementation => DownloadClientImplementation.QBittorrent;

        public Task<IReadOnlyList<DownloadItem>> GetItemsAsync(DownloadClient client, CancellationToken cancellationToken) => Answers[client.Host!](cancellationToken);

        public Task<DownloadClientInfo> TestAsync(DownloadClient client, CancellationToken cancellationToken) => throw new UnreachableException();

        public Task<string> AddAsync(DownloadClient client, DownloadRequest request, CancellationToken cancellationToken) => throw new UnreachableException();

        public Task RemoveAsync(DownloadClient client, string downloadId, bool deleteFiles, CancellationToken cancellationToken) => throw new UnreachableException();
    }
}
