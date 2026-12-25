using Bigarr.Api.Infrastructure.MediaServers;
using Bigarr.Api.Tests.Auth;

namespace Bigarr.Api.Tests.MediaServers;

/// <summary>The real clock, except for the refresh window: over at once, or with <paramref name="hold"/> only when the test closes it.</summary>
public sealed class RefreshWindowClock(bool hold) : TimeProvider
{
    private readonly Lock _lock = new();
    private readonly List<ITimer> _open = [];
    private int _opened;

    /// <summary>Windows opened since the start.</summary>
    public int Opened => Volatile.Read(ref _opened);

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        if (dueTime != MediaServerRefresher.Window)
        {
            return base.CreateTimer(callback, state, dueTime, period);
        }

        if (!hold)
        {
            return base.CreateTimer(callback, state, TimeSpan.Zero, period);
        }

        var timer = base.CreateTimer(callback, state, Timeout.InfiniteTimeSpan, period);
        lock (_lock)
        {
            _open.Add(timer);
        }

        Interlocked.Increment(ref _opened);
        return timer;
    }

    /// <summary>Ends every open window.</summary>
    public void Close()
    {
        lock (_lock)
        {
            _open.ForEach(t => t.Change(TimeSpan.Zero, Timeout.InfiniteTimeSpan));
            _open.Clear();
        }
    }
}

/// <summary>The app without the wait before a refresh, for the tests that are not about it.</summary>
public sealed class ShortRefreshWindowFactory() : BigarrApiFactory(null, null, time: new RefreshWindowClock(hold: false));
