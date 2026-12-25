using System.Collections.Concurrent;
using Bigarr.Api.Infrastructure.Events;
using Bigarr.Api.Tests.Auth;
using Microsoft.Extensions.DependencyInjection;
using static Bigarr.Api.Tests.Import.ImportTestHelpers;

namespace Bigarr.Api.Tests.Hosting;

/// <summary>A quiet event stream still sends bytes: at once, so the client knows it is open, then often enough for a reverse proxy to keep it.</summary>
public sealed class EventStreamPingTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task A_quiet_stream_pings_at_once_then_at_every_tick_and_loses_no_event()
    {
        var clock = new PingClock();
        await using var factory = new ConfiguredBigarrApiFactory(null, null, time: clock);
        var client = await ClientAsync(factory);

        // Nothing is published: the headers and the first ping come on their own.
        using var response = await client.GetAsync("/api/v1/events", HttpCompletionOption.ResponseHeadersRead).WaitAsync(Patience);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync());
        Assert.Equal(["event: ping", "data: "], await NextAsync(reader));

        var second = NextAsync(reader);
        await Task.Delay(200);
        Assert.False(second.IsCompleted);
        clock.Tick();
        Assert.Equal(["event: ping", "data: "], await second);

        // The wait for the next event goes on across the ticks.
        var events = factory.Services.GetRequiredService<EventStream>();
        events.Publish(new ServerEvent(7, "test", "{}", DateTime.UtcNow));
        events.Publish(new ServerEvent(8, "test", "{}", DateTime.UtcNow));
        Assert.Equal(["event: test", "data: {}", "id: 7"], await NextAsync(reader));
        Assert.Equal(["event: test", "data: {}", "id: 8"], await NextAsync(reader));

        clock.Tick();
        Assert.Equal(["event: ping", "data: "], await NextAsync(reader));
    }

    /// <summary>The lines of the next item, up to the blank line that ends it.</summary>
    private static async Task<List<string>> NextAsync(StreamReader reader)
    {
        var lines = new List<string>();
        while (await reader.ReadLineAsync().WaitAsync(Patience) is { Length: > 0 } line)
        {
            lines.Add(line);
        }

        return lines;
    }

    /// <summary>The real clock, except that the 25 s timers only fire when the test says so.</summary>
    private sealed class PingClock : TimeProvider
    {
        private readonly ConcurrentBag<Action> _pings = [];

        public void Tick()
        {
            Assert.NotEmpty(_pings);
            foreach (var ping in _pings)
            {
                ping();
            }
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            if (period != TimeSpan.FromSeconds(25))
            {
                return base.CreateTimer(callback, state, dueTime, period);
            }

            _pings.Add(() => callback(state));
            return base.CreateTimer(callback, state, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }
    }
}
