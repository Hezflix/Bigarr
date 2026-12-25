using System.Collections.Concurrent;
using System.Reflection;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;

namespace Bigarr.Api.Infrastructure.Http;

/// <summary>
/// A 200 that can be sent many times: the JSON of a <typeparamref name="T"/>, written once, and its compressed bodies,
/// each made the first time a client asks for it. The encoding is chosen by the same providers as for any other answer
/// (<see cref="ResponseCompressionExtensions"/>), which leave a body that already has one alone.
/// </summary>
/// <param name="json">What <c>TypedResults.Ok</c> would write for the value. Never changed.</param>
public sealed class KeptJson<T>(byte[] json) : IResult, IEndpointMetadataProvider, IStatusCodeHttpResult
{
    /// <summary>Sent in blocks, so that a slow client holds one of them and not a copy of the whole body.</summary>
    private const int Block = 64 * 1024;

    private readonly ConcurrentDictionary<string, Lazy<Task<byte[]>>> _compressed = new();

    public ReadOnlyMemory<byte> Json => json;

    int? IStatusCodeHttpResult.StatusCode => StatusCodes.Status200OK;

    /// <summary>The contract is the one of <c>Ok</c>.</summary>
    static void IEndpointMetadataProvider.PopulateMetadata(MethodInfo method, EndpointBuilder builder) => Populate<Ok<T>>(method, builder);

    public async Task ExecuteAsync(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        var response = httpContext.Response;
        var ct = httpContext.RequestAborted;
        response.StatusCode = StatusCodes.Status200OK;
        response.ContentType = "application/json; charset=utf-8";
        try
        {
            var body = json;
            if (EncodingFor(httpContext) is { } encoding)
            {
                body = await CompressedAsync(encoding).WaitAsync(ct);
                response.Headers.ContentEncoding = encoding.EncodingName;
                if (!response.Headers.Vary.ToString().Contains(HeaderNames.AcceptEncoding, StringComparison.OrdinalIgnoreCase))
                {
                    response.Headers.Vary = StringValues.Concat(response.Headers.Vary, HeaderNames.AcceptEncoding);
                }
            }

            response.ContentLength = body.Length;
            for (var sent = 0; sent < body.Length; sent += Block)
            {
                await response.Body.WriteAsync(body.AsMemory(sent, Math.Min(Block, body.Length - sent)), ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // The client went away, as TypedResults.Ok takes it.
        }
    }

    private static ICompressionProvider? EncodingFor(HttpContext http)
    {
        var compression = http.RequestServices.GetRequiredService<IResponseCompressionProvider>();
        return compression.CheckRequestAcceptsCompression(http) && compression.ShouldCompressResponse(http) ? compression.GetCompressionProvider(http) : null;
    }

    /// <summary>Not tied to the request that asks first: others wait for the same body.</summary>
    private Task<byte[]> CompressedAsync(ICompressionProvider encoding) =>
        _compressed.GetOrAdd(encoding.EncodingName, _ => new Lazy<Task<byte[]>>(() => Task.Run(() =>
        {
            using var body = new MemoryStream();
            using (var stream = encoding.CreateStream(body))
            {
                stream.Write(json);
            }

            return body.ToArray();
        }))).Value;

    private static void Populate<TResult>(MethodInfo method, EndpointBuilder builder)
        where TResult : IEndpointMetadataProvider => TResult.PopulateMetadata(method, builder);
}
