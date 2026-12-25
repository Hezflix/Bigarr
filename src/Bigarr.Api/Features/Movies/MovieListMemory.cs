using System.Text.Json;
using Bigarr.Api.Infrastructure.Http;
using Bigarr.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;

namespace Bigarr.Api.Features.Movies;

/// <summary>
/// The last film list built, as the finished answer, given again while nothing it depends on has changed: the database,
/// which SQLite itself answers for (<see cref="DataVersion"/>), and today's date, which decides what is released. The
/// list is the same for every user. One at most is held, and none of a library too large to hold.
/// </summary>
/// <remarks>Anything else the list comes to depend on has to be in <see cref="Moment"/>; a test pins what it is given to read.</remarks>
public sealed class MovieListMemory(DataVersion data, TimeProvider time, IOptions<JsonOptions> json)
{
    /// <summary>Of JSON: some 22,000 films. The brotli and gzip bodies add about a fifth.</summary>
    public const int MaximumBytes = 16 * 1024 * 1024;

    private readonly Lock _lock = new();
    private Entry? _last;

    /// <summary>What the list was read from. Equal before and after the build: no query of it saw another state.</summary>
    private sealed record Moment(long Version, DateOnly Today);

    /// <param name="Moment">When the list was asked for.</param>
    /// <param name="List">The list, once built; null when it cannot be given to anyone else.</param>
    private sealed record Entry(Moment Moment, Task<KeptJson<List<MovieSummary>>?> List);

    /// <summary>The list as <paramref name="build"/> would make it now. Requests that come during a build wait for it.</summary>
    public async Task<KeptJson<List<MovieSummary>>> GetAsync(Func<CancellationToken, Task<List<MovieSummary>>> build, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(build);

        if (Now() is not { } asked)
        {
            return Finish(await build(ct));
        }

        Entry entry;
        TaskCompletionSource<KeptJson<List<MovieSummary>>?>? building = null;
        lock (_lock)
        {
            if (_last?.Moment != asked)
            {
                building = new TaskCompletionSource<KeptJson<List<MovieSummary>>?>(TaskCreationOptions.RunContinuationsAsynchronously);
                _last = new Entry(asked, building.Task);
            }

            entry = _last;
        }

        if (building is null)
        {
            // A build that failed, was cancelled or was overtaken by a write says nothing to those who waited: each builds its own.
            return await entry.List.WaitAsync(ct) ?? Finish(await build(ct));
        }

        KeptJson<List<MovieSummary>>? kept = null;
        try
        {
            var answer = Finish(await build(ct));
            if (answer.Json.Length <= MaximumBytes && Now() == asked)
            {
                kept = answer;
            }

            return answer;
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

    private KeptJson<List<MovieSummary>> Finish(List<MovieSummary> list)
    {
        // Not SerializeToUtf8Bytes: it borrows arrays of megabytes from the shared pool, which then keeps them (70 MB measured).
        using var body = new MemoryStream();
        JsonSerializer.Serialize(body, list, json.Value.SerializerOptions);
        return new KeptJson<List<MovieSummary>>(body.ToArray());
    }

    private Moment? Now() => data.Current() is { } version ? new Moment(version, DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime)) : null;
}
