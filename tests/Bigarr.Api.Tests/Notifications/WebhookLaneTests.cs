using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using Bigarr.Api.Features.Notifications;
using Bigarr.Api.Infrastructure.Events;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Api.Tests.Auth;
using Bigarr.Api.Tests.Hosting;
using Bigarr.Domain.Events;
using Bigarr.Domain.Notifications;
using Microsoft.Extensions.DependencyInjection;
using static Bigarr.Api.Tests.Import.ImportTestHelpers;

namespace Bigarr.Api.Tests.Notifications;

/// <summary>Each endpoint is sent to on its own: one that hangs or refuses holds back its own deliveries only.</summary>
public sealed class WebhookLaneTests
{
    private static readonly Dictionary<string, string> Settings = new() { ["Bigarr:Notifications:SweepSeconds"] = "1" };

    [Fact]
    public async Task A_hanging_endpoint_holds_back_only_its_own_deliveries_which_stay_in_order_one_at_a_time()
    {
        await using var receiver = await Receiver.StartAsync();
        using var factory = new ConfiguredBigarrApiFactory(null, Settings);
        var client = await ClientAsync(factory);
        var hung = await AddAsync(client, receiver, "hung");
        var healthy = await AddAsync(client, receiver, "healthy");
        receiver.Hold("hung");

        var ids = await QueueAsync(factory, 3, hung, healthy);
        await DeliveredAsync(client, healthy, 3);
        Assert.Equal(ids[healthy], receiver.Got("healthy"));
        Assert.Equal(ids[hung].Take(1), receiver.Got("hung"));

        // More for both while the first is still on the wire: no second lane for the hanging one.
        var more = await QueueAsync(factory, 2, hung, healthy);
        await DeliveredAsync(client, healthy, 5);
        Assert.Single(receiver.Got("hung"));

        receiver.Release("hung");
        await DeliveredAsync(client, hung, 5);
        Assert.Equal([.. ids[hung], .. more[hung]], receiver.Got("hung"));
        Assert.Equal([.. ids[healthy], .. more[healthy]], receiver.Got("healthy"));
        Assert.Equal(1, receiver.MostAtOnce("hung"));
    }

    [Fact]
    public async Task More_hanging_endpoints_than_lanes_take_turns_with_a_healthy_one()
    {
        await using var receiver = await Receiver.StartAsync();
        using var factory = new ConfiguredBigarrApiFactory(null, new Dictionary<string, string>(Settings) { ["Bigarr:Notifications:TimeoutSeconds"] = "2" });
        var client = await ClientAsync(factory);
        var endpoints = new List<int>();
        for (var i = 0; i < WebhookSender.MaxLanes + 2; i++)
        {
            endpoints.Add(await AddAsync(client, receiver, $"hung{i}"));
            receiver.Hold($"hung{i}");
        }

        // The last in line: every slot is taken by an endpoint with many deliveries left to time out on.
        var healthy = await AddAsync(client, receiver, "healthy");
        endpoints.Add(healthy);
        var ids = await QueueAsync(factory, 10, [.. endpoints]);

        await DeliveredAsync(client, healthy, 10);
        Assert.Equal(ids[healthy], receiver.Got("healthy"));
        Assert.True(receiver.Total < endpoints.Count * 10, "the healthy endpoint waited for every timeout of the others");
        Assert.InRange(receiver.MostAtOnceOverall, 2, WebhookSender.MaxLanes);
    }

    [Fact]
    public async Task A_rate_limit_or_a_failure_of_one_endpoint_does_not_touch_another()
    {
        await using var receiver = await Receiver.StartAsync();
        using var factory = new ConfiguredBigarrApiFactory(null, Settings);
        var client = await ClientAsync(factory);
        var limited = await AddAsync(client, receiver, "limited");
        var failing = await AddAsync(client, receiver, "failing");
        var healthy = await AddAsync(client, receiver, "healthy");
        receiver.Answers["limited"] = new FakeHttpServer.Answer(429, Headers: new Dictionary<string, string> { ["Retry-After"] = "600" });
        receiver.Answers["failing"] = new FakeHttpServer.Answer(500);

        await QueueAsync(factory, 3, limited, failing, healthy);
        await DeliveredAsync(client, healthy, 3);

        // The endpoint that asked to wait got one request, its other deliveries wait as long without an attempt.
        var waiting = await DeliveriesAsync(client, limited, list => list.All(d => d.NextAttemptAt > DateTime.UtcNow.AddMinutes(5)), "the rate limit to hold every delivery");
        Assert.All(waiting, d => Assert.Equal(0, d.Attempts));
        Assert.Single(waiting.Select(d => d.NextAttemptAt).Distinct());
        Assert.Single(receiver.Got("limited"));

        var failed = await DeliveriesAsync(client, failing, list => list.All(d => d.Attempts == 1), "every failure to be recorded");
        Assert.All(failed, d => Assert.Equal(TimeSpan.FromMinutes(1), d.NextAttemptAt - d.LastAttemptAt));
        Assert.Equal(3, receiver.Got("failing").Count);
    }

    [Fact]
    public async Task An_endpoint_edited_switched_off_or_deleted_while_its_lane_runs_counts_from_the_next_delivery()
    {
        await using var receiver = await Receiver.StartAsync();
        using var factory = new ConfiguredBigarrApiFactory(null, Settings);
        var client = await ClientAsync(factory);
        var moved = await AddAsync(client, receiver, "moved");
        var off = await AddAsync(client, receiver, "off");
        var gone = await AddAsync(client, receiver, "gone");
        string[] names = ["moved", "off", "gone"];
        Array.ForEach(names, receiver.Hold);

        var ids = await QueueAsync(factory, 3, moved, off, gone);
        await WaitUntilAsync(() => Task.FromResult(names.All(n => receiver.Got(n).Count == 1) ? names : null), "a request on the wire to each");
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync($"/api/v1/notifications/{moved}", new NotificationEndpointRequest("moved", receiver.Url("elsewhere"), Events: ["test"]), Json)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync($"/api/v1/notifications/{off}", new NotificationEndpointRequest("off", receiver.Url("off"), Enabled: false, Events: ["test"]), Json)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/v1/notifications/{gone}")).StatusCode);
        Array.ForEach(names, receiver.Release);

        await DeliveredAsync(client, moved, 3);
        Assert.Equal(ids[moved].Skip(1), receiver.Got("elsewhere"));
        var left = await DeliveriesAsync(client, off, list => list.All(d => d.State != WebhookDeliveryState.Pending), "the switched off endpoint's deliveries to be settled");
        Assert.Equal(2, left.Count(d => d.LastError == "Endpoint is disabled."));

        // The other lanes still work after one lost its endpoint, and nothing more went to any of the three.
        await QueueAsync(factory, 1, moved);
        await DeliveredAsync(client, moved, 4);
        Assert.All(names, n => Assert.Single(receiver.Got(n)));
    }

    [Fact]
    public async Task A_restart_in_the_middle_of_a_delivery_sends_again_only_what_was_not_accepted()
    {
        await using var receiver = await Receiver.StartAsync();
        var configDirectory = Path.Combine(Path.GetTempPath(), $"bigarr-lanes-{Guid.NewGuid():N}");
        int hung, healthy;
        Dictionary<int, List<long>> ids;
        using (var first = new ConfiguredBigarrApiFactory(configDirectory, Settings, deleteOnDispose: false))
        {
            var client = await ClientAsync(first);
            hung = await AddAsync(client, receiver, "hung");
            healthy = await AddAsync(client, receiver, "healthy");
            receiver.Hold("hung");
            ids = await QueueAsync(first, 2, hung, healthy);
            await DeliveredAsync(client, healthy, 2);
            await WaitUntilAsync(() => Task.FromResult(receiver.Got("hung").Count == 1 ? receiver : null), "the request on the wire");
        }

        receiver.Release("hung");
        using var second = new ConfiguredBigarrApiFactory(configDirectory, Settings);
        var again = await ClientAsync(second);
        var delivered = await DeliveredAsync(again, hung, 2);

        // The interrupted request spent no attempt.
        Assert.All(delivered, d => Assert.Equal(1, d.Attempts));
        Assert.Equal([ids[hung][0], .. ids[hung]], receiver.Got("hung"));
        Assert.Equal(ids[healthy], receiver.Got("healthy"));
    }

    private static async Task<int> AddAsync(HttpClient client, Receiver receiver, string name)
    {
        var created = await client.PostAsJsonAsync("/api/v1/notifications", new NotificationEndpointRequest(name, receiver.Url(name), Events: ["test"]), Json);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        return (await created.Content.ReadFromJsonAsync<NotificationEndpointResponse>(Json))!.Id;
    }

    /// <summary>Makes <paramref name="count"/> events due for every endpoint in one save, the endpoints in turn; their delivery ids in order.</summary>
    private static async Task<Dictionary<int, List<long>>> QueueAsync(BigarrApiFactory factory, int count, params int[] endpoints)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BigarrDbContext>();
        var now = DateTime.UtcNow;
        var deliveries = new List<WebhookDelivery>();
        for (var i = 0; i < count; i++)
        {
            var outboxEvent = new OutboxEvent { Type = "test", Payload = EventJson.Serialize(new TestEvent($"Event {i}")), CreatedAt = now, DispatchedAt = now };
            deliveries.AddRange(endpoints.Select(id => new WebhookDelivery { Event = outboxEvent, EndpointId = id, EventType = "test", NextAttemptAt = now, CreatedAt = now }));
        }

        db.WebhookDeliveries.AddRange(deliveries);
        await db.SaveChangesAsync();
        factory.Services.GetRequiredService<WebhookSignal>().Notify();
        return deliveries.GroupBy(d => d.EndpointId).ToDictionary(g => g.Key, g => g.Select(d => d.Id).Order().ToList());
    }

    private static Task<List<WebhookDeliveryResponse>> DeliveredAsync(HttpClient client, int endpointId, int count) =>
        DeliveriesAsync(client, endpointId, list => list.Count(d => d.State == WebhookDeliveryState.Delivered) == count, $"{count} deliveries to be accepted");

    private static Task<List<WebhookDeliveryResponse>> DeliveriesAsync(HttpClient client, int endpointId, Func<List<WebhookDeliveryResponse>, bool> until, string what) =>
        WaitUntilAsync(async () =>
        {
            var list = (await client.GetFromJsonAsync<List<WebhookDeliveryResponse>>($"/api/v1/notifications/{endpointId}/deliveries", Json))!;
            return until(list) ? list : null;
        }, what);

    /// <summary>One server that plays every endpoint, each under its own path, and can leave some without an answer.</summary>
    private sealed class Receiver : IAsyncDisposable
    {
        private readonly FakeHttpServer _server;
        private readonly ConcurrentDictionary<string, TaskCompletionSource> _held = new();
        private readonly Dictionary<string, (int Now, int Most)> _open = [];

        private Receiver(FakeHttpServer server) => _server = server;

        public ConcurrentDictionary<string, FakeHttpServer.Answer> Answers { get; } = new();

        public int Total => _server.Requests.Count;

        public int MostAtOnceOverall => MostAtOnce(string.Empty);

        public static async Task<Receiver> StartAsync()
        {
            var receiver = new Receiver(await FakeHttpServer.StartAsync());
            receiver._server.Responder = r =>
            {
                var name = r.Path.TrimStart('/');
                return receiver.Answers.GetValueOrDefault(name) ?? new FakeHttpServer.Answer(200, Stream: async (_, aborted) =>
                {
                    receiver.Count(name, 1);
                    try
                    {
                        if (receiver._held.TryGetValue(name, out var held))
                        {
                            await held.Task.WaitAsync(aborted);
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        // the sender stopped waiting
                    }
                    finally
                    {
                        receiver.Count(name, -1);
                    }
                });
            };
            return receiver;
        }

        public string Url(string name) => $"{_server.Url}/{name}";

        public void Hold(string name) => _held[name] = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Release(string name)
        {
            if (_held.TryRemove(name, out var held))
            {
                held.SetResult();
            }
        }

        /// <summary>The delivery ids an endpoint was sent, in the order they came.</summary>
        public List<long> Got(string name) => _server.Requests.Where(r => r.Path == $"/{name}").Select(r => long.Parse(r.Headers[WebhookClient.DeliveryHeader], System.Globalization.CultureInfo.InvariantCulture)).ToList();

        public int MostAtOnce(string name)
        {
            lock (_open)
            {
                return _open.GetValueOrDefault(name).Most;
            }
        }

        public async ValueTask DisposeAsync()
        {
            foreach (var name in _held.Keys)
            {
                Release(name);
            }

            await _server.DisposeAsync();
        }

        private void Count(string name, int by)
        {
            lock (_open)
            {
                foreach (var key in new[] { name, string.Empty })
                {
                    var (now, most) = _open.GetValueOrDefault(key);
                    _open[key] = (now + by, Math.Max(most, now + by));
                }
            }
        }
    }
}
