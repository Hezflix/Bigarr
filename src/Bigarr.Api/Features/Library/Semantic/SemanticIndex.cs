using System.Security.Cryptography;
using System.Text;
using System.Threading.Channels;
using Microsoft.Extensions.Options;

namespace Bigarr.Api.Features.Library.Semantic;

public enum SemanticState
{
    /// <summary>Turned off: no model on disk, nothing in memory.</summary>
    Off = 0,

    /// <summary>The model is being downloaded.</summary>
    Downloading = 1,

    /// <summary>The model is loaded and a pass is catching up with the library: search finds what is read so far.</summary>
    Indexing = 2,

    /// <summary>A pass has caught up with the library; later changes are read as they come.</summary>
    Ready = 3,

    /// <summary>The download or the model failed; turning the feature on again retries.</summary>
    Failed = 4,
}

/// <param name="Indexed">Films and series read with the current model.</param>
/// <param name="Total">Films and series in the library at the last pass.</param>
public sealed record SemanticStatus(SemanticState State, long DownloadedBytes, long TotalBytes, int Indexed, int Total, string? Error);

public readonly record struct SemanticKey(LibraryItemKind Kind, int Id);

/// <param name="Hash">Of the text read, so a pass reads again only what changed.</param>
public sealed record SemanticEntry(SemanticKey Key, ulong Hash, float[] Vector);

/// <summary>
/// Search by description: its state (on, off, downloading, indexing), the model once loaded, and one vector per film
/// and series. The work (download, load, passes over the library, removal) is queued here and done by
/// <see cref="SemanticIndexRunner"/>, one command at a time; the endpoints only read and queue.
/// <para>
/// The state lives on disk: the feature is on when the model is in <c>config/semantic</c>, and turning it off deletes
/// the folder. Nothing is stored in the database, and the index next to the model is a cache a pass can always rebuild.
/// </para>
/// </summary>
public sealed class SemanticIndex
{
    private readonly object _gate = new();
    private readonly Channel<SemanticCommand> _commands = Channel.CreateUnbounded<SemanticCommand>(new UnboundedChannelOptions { SingleReader = true });

    // Searches and the runner embed under the read side; unloading the model takes the write side, so a session is never
    // disposed in the middle of a run.
    private readonly ReaderWriterLockSlim _modelLock = new();

    private readonly IOptions<SemanticOptions> _options;

    private SemanticState _state;
    private long _downloaded;
    private long _totalBytes;
    private int _total;
    private string? _error;
    private ITextEmbedder? _embedder;
    private volatile SemanticEntry[] _entries = [];

    // Turning off cancels every queued and running command of the generation it ends.
    private int _generation;
    private CancellationTokenSource _generationCts = new();
    private bool _syncQueued;

    public SemanticIndex(IOptions<Infrastructure.BigarrOptions> bigarr, IOptions<SemanticOptions> options)
    {
        _options = options;
        Directory = Path.Combine(bigarr.Value.ConfigDirectory, SemanticFiles.Folder);
    }

    /// <summary>Where the model and the index live: <c>config/semantic</c>.</summary>
    public string Directory { get; }

    public ChannelReader<SemanticCommand> Commands => _commands.Reader;

    public SemanticStatus Status
    {
        get
        {
            lock (_gate)
            {
                return new SemanticStatus(_state, _downloaded, _totalBytes, _entries.Length, Math.Max(_total, _entries.Length), _error);
            }
        }
    }

    public IReadOnlyList<SemanticEntry> Entries => _entries;

    /// <summary>Off or failed: start the download. Anything else is already on its way: nothing changes.</summary>
    public SemanticStatus Enable(long totalBytes)
    {
        lock (_gate)
        {
            if (_state is SemanticState.Off or SemanticState.Failed)
            {
                _state = SemanticState.Downloading;
                _downloaded = 0;
                _totalBytes = totalBytes;
                _error = null;
                Queue(SemanticCommandKind.Enable);
            }
        }

        return Status;
    }

    /// <summary>Back to off at once: what runs is cancelled, and the runner deletes the folder once it has stopped.</summary>
    public SemanticStatus Disable()
    {
        lock (_gate)
        {
            _state = SemanticState.Off;
            _downloaded = 0;
            _total = 0;
            _error = null;
            _entries = [];
            _syncQueued = false;
            _generationCts.Cancel();
            _generationCts.Dispose();
            _generationCts = new CancellationTokenSource();
            _generation++;
            Queue(SemanticCommandKind.Disable);
        }

        return Status;
    }

    /// <summary>A pass over the library, when the model is loaded; events coalesce into the one already queued.</summary>
    public void RequestSync()
    {
        lock (_gate)
        {
            if (_state is SemanticState.Indexing or SemanticState.Ready && !_syncQueued)
            {
                _syncQueued = true;
                Queue(SemanticCommandKind.Sync, delay: true);
            }
        }
    }

    /// <summary>A pass now, awaited: the scheduled task's run. Returns its line, or why there was none.</summary>
    public Task<string?> SyncNowAsync(CancellationToken ct)
    {
        var done = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (_state is not (SemanticState.Indexing or SemanticState.Ready))
            {
                return Task.FromResult<string?>("Search by description is off");
            }

            Queue(SemanticCommandKind.Sync, done: done);
        }

        return done.Task.WaitAsync(ct);
    }

    /// <summary>Queued at startup: load the model when it is on disk.</summary>
    public void QueueStart()
    {
        lock (_gate)
        {
            Queue(SemanticCommandKind.Start);
        }
    }

    private void Queue(SemanticCommandKind kind, bool delay = false, TaskCompletionSource<string?>? done = null) =>
        _commands.Writer.TryWrite(new SemanticCommand(kind, _generation, _generationCts.Token, delay, done));

    /// <summary>The command still belongs to the current generation: turning off since has made it moot.</summary>
    public bool IsCurrent(SemanticCommand command)
    {
        lock (_gate)
        {
            return command.Generation == _generation;
        }
    }

    // ---- Written by the runner only. Each write checks the generation: a command cancelled by turning off writes nothing.

    internal void SyncStarted(SemanticCommand command)
    {
        lock (_gate)
        {
            if (command.Generation == _generation && command.Kind == SemanticCommandKind.Sync && command.Done is null)
            {
                _syncQueued = false;
            }
        }
    }

    internal void ReportDownload(int generation, long bytes)
    {
        lock (_gate)
        {
            if (generation == _generation)
            {
                _downloaded = bytes;
            }
        }
    }

    /// <summary>
    /// The model is loaded: indexing, or ready at once when a saved index came with it. <c>Current</c>: the command may go
    /// on. <c>Kept</c>: this embedder is the one in use; when another was loaded first (turned on during the startup
    /// load), that one stays and the caller disposes this one.
    /// </summary>
    internal (bool Current, bool Kept) Loaded(int generation, ITextEmbedder embedder, SemanticEntry[] saved)
    {
        lock (_gate)
        {
            if (generation != _generation)
            {
                return (false, false);
            }

            var kept = _embedder is null;
            if (kept)
            {
                _embedder = embedder;
                _entries = saved;
            }

            _error = null;
            if (_state != SemanticState.Ready)
            {
                // Searchable from now on with what the saved index holds; ready once a pass has caught up with the library.
                _state = SemanticState.Indexing;
            }

            return (true, kept);
        }
    }

    internal void Publish(int generation, SemanticEntry[] entries, int total)
    {
        lock (_gate)
        {
            if (generation == _generation)
            {
                _entries = entries;
                _total = total;
            }
        }
    }

    internal void PassCompleted(int generation)
    {
        lock (_gate)
        {
            if (generation == _generation && _state == SemanticState.Indexing)
            {
                _state = SemanticState.Ready;
            }
        }
    }

    internal void Failed(int generation, string error)
    {
        lock (_gate)
        {
            if (generation == _generation)
            {
                _state = SemanticState.Failed;
                _error = error;
                _entries = [];
            }
        }
    }

    /// <summary>Takes the model out of memory, waiting for any embedding in progress.</summary>
    internal void Unload()
    {
        ITextEmbedder? embedder;
        _modelLock.EnterWriteLock();
        try
        {
            lock (_gate)
            {
                embedder = _embedder;
                _embedder = null;
            }
        }
        finally
        {
            _modelLock.ExitWriteLock();
        }

        embedder?.Dispose();
    }

    /// <summary>Embeds with the loaded model; null when there is none (turned off meanwhile).</summary>
    internal float[]? Embed(Func<ITextEmbedder, float[]> embed)
    {
        _modelLock.EnterReadLock();
        try
        {
            var embedder = _embedder;
            return embedder is null ? null : embed(embedder);
        }
        finally
        {
            _modelLock.ExitReadLock();
        }
    }

    internal string? ModelId
    {
        get
        {
            lock (_gate)
            {
                return _embedder?.ModelId;
            }
        }
    }

    /// <summary>
    /// The films and series whose description matches the term, best first. Short terms (one or two words) are titles,
    /// which the title search answers; and only what clearly stands out from the rest of the library is returned.
    /// </summary>
    public IReadOnlyList<(SemanticKey Key, float Score)> Search(string term, int limit, LibraryItemKind? only = null)
    {
        var entries = _entries;
        if (entries.Length == 0 || LibraryTitleQuery.Normalize(term).Split(' ', StringSplitOptions.RemoveEmptyEntries).Length < MinWords)
        {
            return [];
        }

        var query = Embed(e => e.EmbedQuery(term.Trim()));
        if (query is null || query.Length != entries[0].Vector.Length)
        {
            return [];
        }

        var scores = new float[entries.Length];
        for (var i = 0; i < entries.Length; i++)
        {
            scores[i] = Vectors.Dot(entries[i].Vector, query);
        }

        return [.. SemanticRanking.Standouts(scores, _options.Value.MinStandout)
            .Where(i => only is null || entries[i].Key.Kind == only)
            .Take(limit)
            .Select(i => (entries[i].Key, scores[i]))];
    }

    /// <summary>Fewer words than this are a title, not a description.</summary>
    public const int MinWords = 3;

    /// <summary>What is read of a film or series: its title, year, genres and overview.</summary>
    public static string Passage(string title, int? year, IEnumerable<string> genres, string? overview)
    {
        var text = new StringBuilder(title);
        if (year is { } y)
        {
            text.Append(" (").Append(y).Append(')');
        }

        var genreList = string.Join(", ", genres);
        if (genreList.Length > 0)
        {
            text.Append(". ").Append(genreList);
        }

        if (!string.IsNullOrWhiteSpace(overview))
        {
            text.Append(". ").Append(overview.Trim());
        }

        return text.ToString();
    }

    public static ulong Hash(string text) => BitConverter.ToUInt64(SHA256.HashData(Encoding.UTF8.GetBytes(text)), 0);
}

public enum SemanticCommandKind
{
    Start,
    Enable,
    Sync,
    Disable,
}

/// <param name="Delay">Wait a moment first, so a burst of additions (an import) is read in one pass.</param>
/// <param name="Done">Completed with the pass's line: a scheduled run waits for it.</param>
public sealed record SemanticCommand(SemanticCommandKind Kind, int Generation, CancellationToken Token, bool Delay, TaskCompletionSource<string?>? Done);

/// <summary>Which scores stand out from the library's, in standard deviations above its average.</summary>
public static class SemanticRanking
{
    /// <summary>Below this many films and series, standing out means nothing: with three, any best one does.</summary>
    public const int MinLibrary = 10;

    /// <summary>
    /// The indexes of the scores at least <paramref name="minStandout"/> deviations above the mean, best first. A small
    /// library cannot reach that far (with n scores, none is more than √(n−1) deviations above), so the bar comes down
    /// with it: in a library of 16, the right answers scored 2.3 to 3.5.
    /// </summary>
    public static IEnumerable<int> Standouts(float[] scores, double minStandout)
    {
        var n = scores.Length;
        if (n < MinLibrary)
        {
            return [];
        }

        double mean = 0;
        foreach (var s in scores)
        {
            mean += s;
        }

        mean /= n;
        double variance = 0;
        foreach (var s in scores)
        {
            variance += (s - mean) * (s - mean);
        }

        var deviation = Math.Sqrt(variance / n);
        if (deviation < 1e-6)
        {
            return [];
        }

        var bar = mean + (Math.Min(minStandout, 0.6 * Math.Sqrt(n - 1)) * deviation);
        return Enumerable.Range(0, n).Where(i => scores[i] >= bar).OrderByDescending(i => scores[i]).ThenBy(i => i);
    }
}
