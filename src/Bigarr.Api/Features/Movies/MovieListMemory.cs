using Bigarr.Api.Infrastructure.Persistence;

namespace Bigarr.Api.Features.Movies;

/// <summary>
/// The last film list built, given again while nothing it depends on has changed: the database, which SQLite itself
/// answers for (<see cref="DataVersion"/>), and today's date, which decides what is released. The list is the same for
/// every user. One list at most is held, and none of a library too large to hold.
/// </summary>
public sealed class MovieListMemory(DataVersion data, TimeProvider time)
{
    /// <summary>Under 1 kB a film (6 MB measured for 8,000): 20 MB at most.</summary>
    public const int MaximumFilms = 20_000;

    private readonly Lock _lock = new();
    private Entry? _last;

    /// <summary>What the list was read from. Equal before and after the build: no query of it saw another state.</summary>
    private sealed record Moment(long Version, DateOnly Today);

    /// <param name="Moment">When the list was asked for.</param>
    /// <param name="List">The list, once built; null when it cannot be given to anyone else.</param>
    private sealed record Entry(Moment Moment, Task<List<MovieSummary>?> List);

    /// <summary>The list as <paramref name="build"/> would make it now. Requests that come during a build wait for it. The list is shared: read only.</summary>
    public async Task<List<MovieSummary>> GetAsync(Func<CancellationToken, Task<List<MovieSummary>>> build, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(build);

        if (Now() is not { } asked)
        {
            return await build(ct);
        }

        Entry entry;
        TaskCompletionSource<List<MovieSummary>?>? building = null;
        lock (_lock)
        {
            if (_last?.Moment != asked)
            {
                building = new TaskCompletionSource<List<MovieSummary>?>(TaskCreationOptions.RunContinuationsAsynchronously);
                _last = new Entry(asked, building.Task);
            }

            entry = _last;
        }

        if (building is null)
        {
            // A build that failed, was cancelled or was overtaken by a write says nothing to those who waited: each builds its own.
            return await entry.List.WaitAsync(ct) ?? await build(ct);
        }

        List<MovieSummary>? kept = null;
        try
        {
            var list = await build(ct);
            if (list.Count <= MaximumFilms && Now() == asked)
            {
                kept = list;
            }

            return list;
        }
        finally
        {
            if (kept is null)
            {
                lock (_lock)
                {
                    if (ReferenceEquals(_last, entry))
                    {
                        _last = null;
                    }
                }
            }

            building.SetResult(kept);
        }
    }

    private Moment? Now() => data.Current() is { } version ? new Moment(version, DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime)) : null;
}
