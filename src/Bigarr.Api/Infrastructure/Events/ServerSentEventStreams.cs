using System.Runtime.CompilerServices;

namespace Bigarr.Api.Infrastructure.Events;

public static class ServerSentEventStreams
{
    /// <summary>
    /// An event stream that also ends when the app starts stopping, not only when the client leaves. The web server
    /// stops first and waits for open requests up to the host's shutdown timeout (30 s): an open tab would hold every
    /// shutdown that long, past the container's own stop timeout. The browser reconnects to the restarted app by itself.
    /// </summary>
    public static async IAsyncEnumerable<T> UntilAppStops<T>(
        Func<CancellationToken, IAsyncEnumerable<T>> subscribe,
        IHostApplicationLifetime lifetime,
        [EnumeratorCancellation] CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(subscribe);
        ArgumentNullException.ThrowIfNull(lifetime);

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct, lifetime.ApplicationStopping);
        await using var items = subscribe(stop.Token).GetAsyncEnumerator(stop.Token);
        while (true)
        {
            try
            {
                if (!await items.MoveNextAsync())
                {
                    yield break;
                }
            }
            catch (OperationCanceledException) when (lifetime.ApplicationStopping.IsCancellationRequested && !ct.IsCancellationRequested)
            {
                yield break;
            }

            yield return items.Current;
        }
    }
}
