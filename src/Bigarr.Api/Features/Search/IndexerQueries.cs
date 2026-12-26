using Bigarr.Api.Infrastructure;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Domain.Indexers;
using Microsoft.EntityFrameworkCore;

namespace Bigarr.Api.Features.Search;

public sealed record IndexerQueryResult(Indexer Indexer, IReadOnlyList<ReleaseInfo> Releases, IndexerException? Error);

/// <summary>Every indexer in parallel, each with its own timeout; a failing indexer is a line in the result, never an exception.</summary>
public static class IndexerQueries
{
    /// <summary>
    /// Must stay longer than <c>TorznabClient.RequestTimeout</c> by the wait a request can spend on the indexer's rate
    /// limit. If this deadline fired first, the request would be cancelled from outside, which the gateway does not
    /// count: an indexer that never answers would cost this wait on every search and never be paused.
    /// </summary>
    public static readonly TimeSpan PerIndexerTimeout = TimeSpan.FromSeconds(90);

    /// <summary>How often a search tells what arrived: a burst of answers is one step, not one per indexer.</summary>
    public static readonly TimeSpan ProgressInterval = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// A failed indexer brings nothing, even when some of its requests were answered: what a feed pass or an automatic
    /// search needs, since either would act on half an answer as if it were the whole one.
    /// </summary>
    public static async Task<IndexerQueryResult[]> RunAsync(
        IReadOnlyList<Indexer> indexers,
        Func<Indexer, CancellationToken, Task<IReadOnlyList<ReleaseInfo>>> query,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(indexers);
        ArgumentNullException.ThrowIfNull(query);

        return await Task.WhenAll(indexers.Select(indexer => AskAsync(indexer, query, () => [], ct)));
    }

    /// <summary>
    /// For a user who reads the list and its errors: a failed indexer brings its error and the releases it had already
    /// found, which <paramref name="query"/> hands over as its requests are answered.
    /// </summary>
    /// <param name="arrived">
    /// Told what came in while other indexers are still being asked: once at the start with nothing, then the new results
    /// and the indexers still asked. Never told the last ones, which are the end of the search. One call at a time.
    /// </param>
    public static async Task<IndexerQueryResult[]> RunKeepingFoundAsync(
        IReadOnlyList<Indexer> indexers,
        Func<Indexer, Action<IReadOnlyList<ReleaseInfo>>, CancellationToken, Task<IReadOnlyList<ReleaseInfo>>> query,
        CancellationToken ct,
        Func<IReadOnlyList<IndexerQueryResult>, IReadOnlyList<Indexer>, Task>? arrived = null)
    {
        ArgumentNullException.ThrowIfNull(indexers);
        ArgumentNullException.ThrowIfNull(query);

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var asked = indexers.Select(indexer =>
        {
            var found = new Dictionary<string, ReleaseInfo>(StringComparer.Ordinal);
            void Keep(IReadOnlyList<ReleaseInfo> releases)
            {
                foreach (var release in releases)
                {
                    found.TryAdd(release.Guid, release);
                }
            }

            return AskAsync(indexer, (i, token) => query(i, Keep, token), () => found.Values.ToList(), stop.Token);
        }).ToArray();
        var all = Task.WhenAll(asked);
        if (arrived is null)
        {
            return await all;
        }

        try
        {
            await arrived([], indexers);
            var told = new bool[asked.Length];
            while (true)
            {
                await Task.WhenAny(asked.Where((_, i) => !told[i]));
                var done = asked.Select(a => a.IsCompleted).ToArray();
                if (done.All(d => d))
                {
                    return await all;
                }

                var results = new List<IndexerQueryResult>();
                for (var i = 0; i < asked.Length; i++)
                {
                    if (done[i] && !told[i])
                    {
                        told[i] = true;
                        results.Add(await asked[i]);
                    }
                }

                await arrived(results, indexers.Where((_, i) => !done[i]).ToList());
                await Task.WhenAny(all, Task.Delay(ProgressInterval, stop.Token));
            }
        }
        catch
        {
            await stop.CancelAsync(); // nobody reads the answers any more
            throw;
        }
    }

    private static async Task<IndexerQueryResult> AskAsync(
        Indexer indexer,
        Func<Indexer, CancellationToken, Task<IReadOnlyList<ReleaseInfo>>> query,
        Func<IReadOnlyList<ReleaseInfo>> foundBeforeFailure,
        CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(PerIndexerTimeout);
        try
        {
            return new IndexerQueryResult(indexer, await query(indexer, timeout.Token), null);
        }
        catch (IndexerException ex)
        {
            return new IndexerQueryResult(indexer, foundBeforeFailure(), ex);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new IndexerQueryResult(indexer, foundBeforeFailure(), new IndexerException(IndexerFailureKind.Unreachable, $"No answer within {PerIndexerTimeout.TotalSeconds:0} seconds."));
        }
    }
}

/// <summary>The indexers an interactive search asks: every one with interactive search on, or the user's pick among them.</summary>
public static class InteractiveIndexers
{
    /// <param name="indexerIds">The user's pick for this one search; null or empty asks every enabled indexer.</param>
    public static async Task<Result<List<Indexer>>> SelectAsync(BigarrDbContext db, IReadOnlyCollection<int>? indexerIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        var enabled = await db.Indexers.AsNoTracking().Where(i => i.EnableInteractiveSearch).OrderBy(i => i.Priority).ToListAsync(ct);
        if (enabled.Count == 0)
        {
            return Failure.Invalid("No indexer available", "No indexer has interactive search enabled. Add one in Settings → Indexers.");
        }

        if (indexerIds is not { Count: > 0 })
        {
            return Result<List<Indexer>>.Ok(enabled);
        }

        // A pick names indexers that can be searched: one deleted or switched off since the page loaded is refused, not
        // silently dropped, so the results never claim to cover an indexer that was not asked.
        var unknown = indexerIds.Where(id => enabled.All(i => i.Id != id)).Distinct().ToList();
        if (unknown.Count > 0)
        {
            return Failure.Invalid("Unknown indexer", $"Indexer(s) {string.Join(", ", unknown)} do not exist or have interactive search off.");
        }

        return Result<List<Indexer>>.Ok(enabled.Where(i => indexerIds.Contains(i.Id)).ToList());
    }
}
