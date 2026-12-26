using System.Collections.Concurrent;

namespace Bigarr.Api.Features.Downloads;

/// <summary>
/// One grab at a time per version. RSS, the searches and the user can choose a release for the same film or episodes at
/// the same moment: the second one waits for the first to be recorded, then finds it, before any client is called.
/// Other versions do not wait, so a slow client holds back only the version it is asked for.
/// </summary>
public sealed class GrabGate
{
    private readonly ConcurrentDictionary<(bool Series, int VersionId), SemaphoreSlim> _versions = new();

    public async Task<IDisposable> EnterAsync(bool series, int versionId, CancellationToken ct)
    {
        var gate = _versions.GetOrAdd((series, versionId), _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        return new Turn(gate);
    }

    private sealed class Turn(SemaphoreSlim gate) : IDisposable
    {
        public void Dispose() => gate.Release();
    }
}
