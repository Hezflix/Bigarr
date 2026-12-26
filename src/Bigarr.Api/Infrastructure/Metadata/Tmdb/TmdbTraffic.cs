namespace Bigarr.Api.Infrastructure.Metadata.Tmdb;

/// <summary>
/// Counts every request the app sends to TMDB, so that a library scan reads ahead only at the pace TMDB leaves free: it
/// allows "somewhere in the 40 requests per second range" (developer.themoviedb.org/docs/rate-limiting). Only the scan
/// waits here; a page's request is counted and leaves at once.
/// </summary>
public sealed class TmdbTraffic(TimeProvider time)
{
    /// <summary>Requests a second, everything included, above which the scan stops reading ahead.</summary>
    public const int AheadPerSecond = 30;

    /// <summary>How long after a 429 the scan asks about one folder at a time.</summary>
    public static readonly TimeSpan OneAtATimeAfterLimit = TimeSpan.FromMinutes(10);

    private static readonly TimeSpan Gap = TimeSpan.FromSeconds(1.0 / AheadPerSecond);
    private static readonly TimeSpan MaxDebt = TimeSpan.FromSeconds(1);
    private static readonly AsyncLocal<Task?> ScanTurn = new();

    private readonly long _start = time.GetTimestamp();
    private readonly Lock _lock = new();
    private TimeSpan _free;
    private TimeSpan _restUntil;
    private TimeSpan _oneAtATimeUntil;

    /// <summary>The requests of the calling async method are a scan's; they are read-ahead until <paramref name="turn"/> completes.</summary>
    public static void MarkAsScan(Task turn) => ScanTurn.Value = turn;

    /// <summary>TMDB answered 429: the scan sends nothing before <paramref name="retryAfter"/>, then one request at a time.</summary>
    public void Limited(TimeSpan retryAfter)
    {
        lock (_lock)
        {
            var now = Now();
            _restUntil = Max(_restUntil, now + retryAfter);
            _oneAtATimeUntil = now + OneAtATimeAfterLimit;
        }
    }

    /// <summary>Called before each request; returns when it may leave.</summary>
    public async Task BeforeRequestAsync(CancellationToken ct)
    {
        TimeSpan slot;
        lock (_lock)
        {
            var now = Now();
            slot = Max(_free, now);
            _free = slot + Gap < now + MaxDebt ? slot + Gap : now + MaxDebt;
        }

        if (ScanTurn.Value is not { } turn)
        {
            return;
        }

        while (true)
        {
            TimeSpan now, rest;
            bool oneAtATime;
            lock (_lock)
            {
                now = Now();
                rest = _restUntil - now;
                oneAtATime = now < _oneAtATimeUntil;
            }

            if (turn.IsCompleted)
            {
                if (rest <= TimeSpan.Zero)
                {
                    return;
                }

                await Task.Delay(rest, time, ct);
            }
            else if (oneAtATime)
            {
                await turn.WaitAsync(ct);
            }
            else if (slot > now)
            {
                await await Task.WhenAny(turn, Task.Delay(slot - now, time, ct));
            }
            else
            {
                return;
            }
        }
    }

    private TimeSpan Now() => time.GetElapsedTime(_start);

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;
}
