using System.Collections.Concurrent;

namespace Bigarr.Api.Features.Import;

/// <summary>How far a running manual import got: the files it went through (imported or not) out of those asked.</summary>
public sealed record ManualImportProgressResponse(int Done, int Total);

/// <summary>
/// The manual imports running now, under the id the browser chose for each, so the dialog can count the files while
/// the request is still open. In memory and only while the import runs: an unknown id is one not started or finished.
/// </summary>
public sealed class ManualImportProgress
{
    private readonly ConcurrentDictionary<Guid, ManualImportProgressResponse> _running = new();

    public ManualImportProgressResponse? Get(Guid id) => _running.TryGetValue(id, out var progress) ? progress : null;

    /// <summary>Counts <paramref name="total"/> files under <paramref name="id"/> until the returned scope is disposed; a null id counts nothing.</summary>
    public Scope Start(Guid? id, int total)
    {
        if (id is { } key)
        {
            _running[key] = new ManualImportProgressResponse(0, total);
        }

        return new Scope(this, id);
    }

    public sealed class Scope(ManualImportProgress owner, Guid? id) : IDisposable
    {
        /// <summary>One more file went through.</summary>
        public void Advance()
        {
            if (id is { } key)
            {
                owner._running.AddOrUpdate(key, _ => new ManualImportProgressResponse(1, 1), (_, p) => p with { Done = p.Done + 1 });
            }
        }

        public void Dispose()
        {
            if (id is { } key)
            {
                owner._running.TryRemove(key, out _);
            }
        }
    }
}
