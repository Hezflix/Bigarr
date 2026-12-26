using Bigarr.Domain.Library;
using Bigarr.Domain.Metadata;

namespace Bigarr.Api.Features.Library;

/// <summary>Which film a folder is, or why it is none.</summary>
public sealed record FilmLookup(MovieMetadata? Movie, UnmappedReason Reason, string? Detail);

/// <summary>
/// Asks about the next folders of a scan while the scan stores the current one. An answer is only a head start: a lookup
/// that failed is dropped and the folder asked about again at its turn, as if nothing had been read ahead.
/// </summary>
public sealed class ScanAhead(IReadOnlyList<DirectoryInfo> folders, Func<DirectoryInfo, Task, CancellationToken, Task<FilmLookup?>> ask, CancellationToken ct) : IAsyncDisposable
{
    /// <summary>Folders asked about beyond the current one.</summary>
    public const int Depth = 4;

    /// <summary>After a failure, folders the provider must answer in a row, one at a time, before reading ahead again.</summary>
    public const int CalmFolders = 20;

    private readonly CancellationTokenSource _stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
    private readonly Dictionary<DirectoryInfo, (TaskCompletionSource Turn, Task<FilmLookup?> Lookup)> _underWay = [];
    private int _reached = -1;
    private int _started;
    private int _resumeAt;

    /// <summary>The scan is at <paramref name="folder"/>, the one after the last reached.</summary>
    public void Reach(DirectoryInfo folder)
    {
        if (_reached >= 0 && _underWay.TryGetValue(folders[_reached], out var last) && last.Lookup.IsCompleted)
        {
            _ = last.Lookup.Exception;
            _underWay.Remove(folders[_reached]);
        }

        _reached++;
        if (_underWay.TryGetValue(folder, out var current))
        {
            current.Turn.SetResult();
        }

        _started = Math.Max(_started, _reached + 1);
        for (; _reached >= _resumeAt && _started < folders.Count && _started <= _reached + Depth; _started++)
        {
            var next = folders[_started];
            var turn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _underWay[next] = (turn, Task.Run(() => ask(next, turn.Task, _stop.Token)));
        }
    }

    /// <summary>What was found ahead for the folder reached; null when it has to be asked about now.</summary>
    public async Task<FilmLookup?> AnswerAsync(DirectoryInfo folder)
    {
        if (!_underWay.TryGetValue(folder, out var current))
        {
            return null;
        }

        try
        {
            var answer = await current.Lookup;
            if (answer is not { Reason: UnmappedReason.MetadataError, Movie: null })
            {
                return answer;
            }
        }
        catch (Exception)
        {
            // Raised again, and reported, when the folder is asked about at its turn.
        }

        Failed();
        return null;
    }

    /// <summary>The provider failed for the folder reached: one at a time for a while.</summary>
    public void Failed() => _resumeAt = _reached + 1 + CalmFolders;

    /// <summary>Left early, the scan waits for the lookups it stops: they use its services.</summary>
    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await Task.WhenAll(_underWay.Values.Select(l => l.Lookup)).ContinueWith(static t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        _stop.Dispose();
    }
}
