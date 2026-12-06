using Bigarr.Api.Features.Server.Tasks;
using Bigarr.Api.Infrastructure.Events;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Domain.Events;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Bigarr.Api.Features.Library.Semantic;

/// <summary>
/// Does the work of search by description, one command at a time: loads the model at startup, downloads it when the
/// feature is turned on, reads the library into vectors, deletes everything when it is turned off. A film or series
/// added or deleted queues a pass; the hourly task catches what changed otherwise (a metadata refresh).
/// </summary>
public sealed class SemanticIndexRunner(
    SemanticIndex index,
    IModelDownloader downloader,
    ITextEmbedderLoader loader,
    EventStream events,
    IServiceScopeFactory scopeFactory,
    IOptions<SemanticOptions> options,
    ILogger<SemanticIndexRunner> logger) : BackgroundService
{
    // Saved every so often during a pass, so a restart in the middle of the first one keeps what was read.
    private const int SaveEvery = 200;
    private const int PublishEvery = 25;

    private static readonly HashSet<Type> LibraryEventTypes = [typeof(MovieAdded), typeof(MovieDeleted), typeof(SeriesAdded), typeof(SeriesDeleted)];

    private static readonly HashSet<string> LibraryEvents = DomainEventCatalog.Entries.Where(e => LibraryEventTypes.Contains(e.Clr)).Select(e => e.Type).ToHashSet(StringComparer.Ordinal);

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        index.QueueStart();
        return Task.WhenAll(ListenAsync(stoppingToken), DrainAsync(stoppingToken));
    }

    private async Task ListenAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var serverEvent in events.SubscribeAsync(ct))
            {
                if (LibraryEvents.Contains(serverEvent.Type))
                {
                    index.RequestSync();
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // shutting down
        }
    }

    private async Task DrainAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var command in index.Commands.ReadAllAsync(stoppingToken))
            {
                await RunAsync(command, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // shutting down
        }
    }

    private async Task RunAsync(SemanticCommand command, CancellationToken stoppingToken)
    {
        if (command.Kind == SemanticCommandKind.Disable)
        {
            // Cancelled already: whatever ran has stopped. The folder goes with the model in it.
            index.Unload();
            DeleteFolder();
            return;
        }

        if (!index.IsCurrent(command))
        {
            command.Done?.TrySetResult("Search by description was turned off");
            return;
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(command.Token, stoppingToken);
        var ct = linked.Token;
        try
        {
            if (command.Delay)
            {
                await Task.Delay(options.Value.EventDelay, ct);
            }

            switch (command.Kind)
            {
                case SemanticCommandKind.Start:
                    if (downloader.IsInstalled(index.Directory) && await LoadAsync(command.Generation, ct))
                    {
                        await PassAsync(command, ct);
                    }

                    break;
                case SemanticCommandKind.Enable:
                    await downloader.DownloadAsync(index.Directory, new Progress(index, command.Generation), ct);
                    if (await LoadAsync(command.Generation, ct))
                    {
                        await PassAsync(command, ct);
                    }

                    break;
                case SemanticCommandKind.Sync:
                    var line = await PassAsync(command, ct);
                    command.Done?.TrySetResult(line);
                    break;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            command.Done?.TrySetCanceled(ct);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Search by description: {Command} failed", command.Kind);
            command.Done?.TrySetException(ex);
            if (command.Kind is SemanticCommandKind.Start or SemanticCommandKind.Enable)
            {
                index.Unload();
                index.Failed(command.Generation, Describe(ex));
            }
        }
    }

    /// <summary>What the settings page shows for a failure: the runtime missing is the one worth naming.</summary>
    private static string Describe(Exception ex) => ex switch
    {
        // The loader lists every path it tried: the first line says enough, the log keeps the rest.
        DllNotFoundException or TypeInitializationException or EntryPointNotFoundException =>
            "ONNX Runtime could not be loaded on this system: " + ex.GetBaseException().Message.Split('\n')[0].Split(". ")[0].TrimEnd('.') + ".",
        HttpRequestException http => "The model could not be downloaded: " + http.Message,
        _ => ex.GetBaseException().Message,
    };

    private async Task<bool> LoadAsync(int generation, CancellationToken ct)
    {
        var embedder = await Task.Run(() => loader.Load(index.Directory), ct);
        var saved = SemanticIndexStore.Load(Path.Combine(index.Directory, SemanticFiles.Index), embedder.ModelId);
        var (current, kept) = index.Loaded(generation, embedder, saved);
        if (!kept)
        {
            // Not the current generation, or a model loaded already (turned on during the startup load).
            embedder.Dispose();
        }

        return current;
    }

    /// <summary>
    /// Reads what is new or changed since the last pass and drops what left the library. Changed entries keep their old
    /// vector until the new one is ready, so a film never drops out of the results while it is read again.
    /// </summary>
    private async Task<string> PassAsync(SemanticCommand command, CancellationToken ct)
    {
        index.SyncStarted(command);
        var modelId = index.ModelId;
        if (modelId is null)
        {
            return "Search by description is off";
        }

        var items = await ReadLibraryAsync(ct);
        var previous = index.Entries.ToDictionary(e => e.Key);
        var current = new Dictionary<SemanticKey, SemanticEntry>(items.Count);
        var todo = new List<(SemanticKey Key, ulong Hash, string Text)>();
        foreach (var (key, text) in items)
        {
            var hash = SemanticIndex.Hash(text);
            if (previous.TryGetValue(key, out var known))
            {
                current[key] = known;
                if (known.Hash == hash)
                {
                    continue;
                }
            }

            todo.Add((key, hash, text));
        }

        var removed = previous.Keys.Count(k => !current.ContainsKey(k));
        var indexPath = Path.Combine(index.Directory, SemanticFiles.Index);
        index.Publish(command.Generation, [.. current.Values], items.Count);

        var done = 0;
        foreach (var (key, hash, text) in todo)
        {
            ct.ThrowIfCancellationRequested();
            var vector = index.Embed(e => e.EmbedPassage(text));
            if (vector is null)
            {
                return "Search by description was turned off";
            }

            current[key] = new SemanticEntry(key, hash, vector);
            done++;
            if (done % PublishEvery == 0)
            {
                index.Publish(command.Generation, [.. current.Values], items.Count);
            }

            if (done % SaveEvery == 0 && index.IsCurrent(command))
            {
                SemanticIndexStore.Save(indexPath, modelId, current.Values);
            }

            // Lets the server breathe between two items on a small machine.
            await Task.Yield();
        }

        index.Publish(command.Generation, [.. current.Values], items.Count);
        if ((done > 0 || removed > 0 || !File.Exists(indexPath)) && index.IsCurrent(command))
        {
            SemanticIndexStore.Save(indexPath, modelId, current.Values);
        }

        index.PassCompleted(command.Generation);
        return $"{done} read, {removed} removed, {current.Count} in the index";
    }

    private async Task<List<(SemanticKey Key, string Text)>> ReadLibraryAsync(CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BigarrDbContext>();
        var movies = await db.Movies.AsNoTracking().Select(m => new { m.Id, m.Title, m.Year, m.Genres, m.Overview }).ToListAsync(ct);
        var series = await db.Series.AsNoTracking().Select(s => new { s.Id, s.Title, s.Year, s.Genres, s.Overview }).ToListAsync(ct);
        return
        [
            .. movies.Select(m => (new SemanticKey(LibraryItemKind.Movie, m.Id), SemanticIndex.Passage(m.Title, m.Year, m.Genres, m.Overview))),
            .. series.Select(s => (new SemanticKey(LibraryItemKind.Series, s.Id), SemanticIndex.Passage(s.Title, s.Year, s.Genres, s.Overview))),
        ];
    }

    private void DeleteFolder()
    {
        try
        {
            if (Directory.Exists(index.Directory))
            {
                Directory.Delete(index.Directory, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Search by description: could not delete {Directory}", index.Directory);
        }
    }

    private sealed class Progress(SemanticIndex index, int generation) : IProgress<long>
    {
        public void Report(long value) => index.ReportDownload(generation, value);
    }
}

/// <summary>The safety net under the events: a metadata refresh changes overviews without saying so.</summary>
public sealed class SemanticIndexJob(SemanticIndex index) : IScheduledJob
{
    public const string JobName = "semanticIndex";

    public string Name => JobName;

    public string DisplayName => "Search by description";

    public TimeSpan Interval => TimeSpan.FromHours(1);

    public bool Enabled => true;

    public TimeSpan InitialDelay => TimeSpan.FromMinutes(15);

    public bool LongRunning => true;

    public Task<string?> RunAsync(CancellationToken ct) => index.SyncNowAsync(ct);
}
