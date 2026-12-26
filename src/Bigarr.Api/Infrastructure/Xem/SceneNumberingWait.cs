using System.Collections.Concurrent;
using Bigarr.Api.Features.Search;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Domain.Tv;
using Microsoft.EntityFrameworkCore;

namespace Bigarr.Api.Infrastructure.Xem;

/// <summary>
/// The shows just added whose scene numbering TheXEM has not given yet. The add answers without waiting; what matches
/// releases or files to episodes waits here for the answer or the failure, whichever a caller of TheXEM would get.
/// A failure leaves the show as it always did: no scene numbers, first in line for the slow pass.
/// The wait is written in <see cref="Series.SceneNumberingRefreshedAt"/> (a time before
/// <see cref="Series.SceneNumberingAskedBefore"/>), so a restart asks again, and searches when a search was waiting.
/// </summary>
public sealed class SceneNumberingWait(IServiceScopeFactory scopes, SeriesSearchQueue searches, ILogger<SceneNumberingWait> logger) : IHostedService, IDisposable
{
    /// <summary>TheXEM is being asked. The same plus one second per <see cref="SearchTrigger"/> value: a search waits too.</summary>
    public static readonly DateTime Asked = DateTime.UnixEpoch;

    /// <summary>How long an add stays for TheXEM's answer before it goes on without it.</summary>
    public static readonly TimeSpan Grace = TimeSpan.FromMilliseconds(500);

    private readonly ConcurrentDictionary<int, Task> _shows = new();
    private readonly ConcurrentDictionary<int, Task> _versions = new();
    private readonly CancellationTokenSource _stopping = new();
    private bool _disposed;

    public bool IsWaiting(int seriesId) => _shows.ContainsKey(seriesId);

    /// <summary>What a search of this version has to wait for; null when nothing.</summary>
    public Task? WaitOf(int versionId) => _versions.GetValueOrDefault(versionId);

    /// <summary>Returns once none of these shows waits for TheXEM; at once for every other show.</summary>
    public async Task WhenKnownAsync(IEnumerable<int> seriesIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(seriesIds);
        if (_shows.IsEmpty)
        {
            return;
        }

        foreach (var id in seriesIds)
        {
            if (_shows.TryGetValue(id, out var known))
            {
                await known.WaitAsync(ct);
            }
        }
    }

    /// <summary>Asks TheXEM about a show saved with <see cref="Asked"/>; the task completes once its numbering is known, or cannot be.</summary>
    public Task Start(int seriesId, IReadOnlyCollection<int> versionIds)
    {
        ArgumentNullException.ThrowIfNull(versionIds);
        var known = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_shows.TryAdd(seriesId, known.Task))
        {
            return WhenKnownAsync([seriesId], CancellationToken.None);
        }

        foreach (var id in versionIds)
        {
            _versions[id] = known.Task;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await NumberAsync(seriesId, _stopping.Token);
            }
            finally
            {
                foreach (var id in versionIds)
                {
                    _versions.TryRemove(id, out _);
                }

                _shows.TryRemove(seriesId, out _);
                known.SetResult();
            }
        });
        return known.Task;
    }

    /// <summary>Writes that this search waits, for a restart: it then looks for every wanted episode of the show.</summary>
    public async Task RememberSearchAsync(SeriesSearchRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.EpisodeIds is not null && request.Trigger != SearchTrigger.Added)
        {
            return; // a few episodes asked by hand, not the show's first search
        }

        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<BigarrDbContext>();
            await db.Series
                .Where(s => s.Versions.Any(v => v.Id == request.VersionId) && s.SceneNumberingRefreshedAt < Domain.Tv.Series.SceneNumberingAskedBefore)
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.SceneNumberingRefreshedAt, Asked.AddSeconds((int)request.Trigger)), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "The waiting search of version {VersionId} could not be written down: a restart would forget it", request.VersionId);
        }
    }

    /// <summary>Takes up the shows a stop interrupted, before anything searches or scans.</summary>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BigarrDbContext>();
        var interrupted = await db.Series.AsNoTracking()
            .Where(s => s.SceneNumberingRefreshedAt < Domain.Tv.Series.SceneNumberingAskedBefore)
            .OrderBy(s => s.Id)
            .Select(s => new { s.Id, At = s.SceneNumberingRefreshedAt!.Value, Versions = s.Versions.Select(v => v.Id).ToList() })
            .ToListAsync(cancellationToken);
        foreach (var show in interrupted)
        {
            _ = Start(show.Id, show.Versions);
            if (show.At > Asked)
            {
                foreach (var version in show.Versions)
                {
                    searches.TryEnqueue(new SeriesSearchRequest(version, null, (SearchTrigger)(int)(show.At - Asked).TotalSeconds));
                }
            }
        }
    }

    /// <summary>A show still waiting keeps its mark: the next start takes it up.</summary>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_disposed)
        {
            return; // a host stopped again after its disposal
        }

        await _stopping.CancelAsync();
        await Task.WhenAll(_shows.Values).WaitAsync(cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    public void Dispose()
    {
        _disposed = true;
        _stopping.Dispose();
    }

    private async Task NumberAsync(int seriesId, CancellationToken ct)
    {
        try
        {
            await using (var scope = scopes.CreateAsyncScope())
            {
                await scope.ServiceProvider.GetRequiredService<XemService>().NumberSavedSeriesAsync(seriesId, ct);
            }
        }
        catch (Exception) when (ct.IsCancellationRequested)
        {
            return;
        }
        catch (DbUpdateConcurrencyException)
        {
            logger.LogDebug("Series {SeriesId} was deleted while TheXEM was asked about it", seriesId);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "The scene numbering of series {SeriesId} could not be written", seriesId);
        }

        try
        {
            // Still marked: TheXEM did not answer. Never read, as after any failure.
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<BigarrDbContext>().Series
                .Where(s => s.Id == seriesId && s.SceneNumberingRefreshedAt < Domain.Tv.Series.SceneNumberingAskedBefore)
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.SceneNumberingRefreshedAt, (DateTime?)null), ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogError(ex, "Series {SeriesId} stays marked as waiting for TheXEM until the next start or pass", seriesId);
        }
        catch (OperationCanceledException)
        {
            // stopping: the mark stays, the next start takes it up
        }
    }
}
