using System.Buffers.Text;
using System.IO.Pipelines;
using System.Security.Cryptography;
using System.Text.Json;
using Bigarr.Api.Infrastructure.Auth;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace Bigarr.Api.Infrastructure.Http;

/// <summary>
/// For a big list that rarely changes between two visits: the browser keeps its copy and asks each time whether it is
/// still good (<c>If-None-Match</c>). The query runs either way, so the answer is never stale; an unchanged list then
/// costs a 304 with no body instead of compressing and sending megabytes.
/// </summary>
public static class RevalidatedJson
{
    // The answer depends on who asks: without Cookie and the key here, a page that asks for the browser's copy as it is
    // (force-cache) gets the one of a session that has ended. Accept-Encoding is the compression's own, needed on a 304
    // too, which it never sees.
    private static readonly string Vary = string.Join(", ", HeaderNames.AcceptEncoding, HeaderNames.Cookie, ApiKeyAuthenticationOptions.HeaderName);

    private const int FlushEvery = 1024 * 1024;

    /// <summary>
    /// Only a 200 with a value is tagged: the filter runs after the authorization and lets every other answer (401, 403,
    /// a problem, an exception) through untouched.
    /// </summary>
    public static RouteHandlerBuilder WithRevalidation(this RouteHandlerBuilder endpoint) =>
        endpoint.AddEndpointFilter(async (context, next) =>
        {
            var result = await next(context);
            return result is IStatusCodeHttpResult { StatusCode: StatusCodes.Status200OK } and IValueHttpResult { Value: { } value }
                ? await TagAsync(context.HttpContext, value)
                : result;
        });

    private static async Task<IResult> TagAsync(HttpContext http, object value)
    {
        // The tag goes out before the body, so the JSON is written in full first: in the pipe's pooled 64 KB blocks,
        // never one array of megabytes. No pause threshold, as nothing reads before the end.
        var options = http.RequestServices.GetRequiredService<IOptions<JsonOptions>>().Value.SerializerOptions;
        var pipe = new Pipe(new PipeOptions(pauseWriterThreshold: 0, resumeWriterThreshold: 0, minimumSegmentSize: 64 * 1024, useSynchronizationContext: false));
        try
        {
            await JsonSerializer.SerializeAsync(pipe.Writer, value, options.GetTypeInfo(value.GetType()), http.RequestAborted);
            await pipe.Writer.CompleteAsync();

            var tag = await TagOfAsync(pipe.Reader, http.RequestAborted);
            var headers = http.Response.Headers;
            headers.ETag = tag.ToString();
            headers.CacheControl = "private, no-cache";
            headers.Vary = Vary;
            if (!http.Request.GetTypedHeaders().IfNoneMatch.Any(known => known.Equals(EntityTagHeaderValue.Any) || known.Compare(tag, useStrongComparison: false)))
            {
                return new Body(pipe.Reader);
            }

            await pipe.Reader.CompleteAsync();
            return TypedResults.StatusCode(StatusCodes.Status304NotModified);
        }
        catch
        {
            // Hands the blocks back to the pool.
            await pipe.Writer.CompleteAsync();
            await pipe.Reader.CompleteAsync();
            throw;
        }
    }

    /// <summary>Weak, as the same tag covers the plain, gzip and brotli bodies. Hashes the JSON and leaves it in the pipe.</summary>
    private static async Task<EntityTagHeaderValue> TagOfAsync(PipeReader json, CancellationToken ct)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var read = await json.ReadAsync(ct);
        foreach (var block in read.Buffer)
        {
            hash.AppendData(block.Span);
        }

        json.AdvanceTo(read.Buffer.Start);
        return new EntityTagHeaderValue($"\"{Base64Url.EncodeToString(hash.GetHashAndReset())}\"", isWeak: true);
    }

    private sealed class Body(PipeReader json) : IResult
    {
        public async Task ExecuteAsync(HttpContext http)
        {
            http.Response.ContentType = "application/json; charset=utf-8";
            try
            {
                // Block by block, each handed back once it is written: a slow client does not hold the whole list.
                var unsent = 0;
                while ((await json.ReadAsync(http.RequestAborted)).Buffer is { IsEmpty: false } rest)
                {
                    var length = rest.First.Length;
                    await http.Response.Body.WriteAsync(rest.First, http.RequestAborted);
                    json.AdvanceTo(rest.GetPosition(length));

                    // Brotli keeps what it has compressed to itself until the end unless told: the download starts now.
                    if ((unsent += length) >= FlushEvery)
                    {
                        unsent = 0;
                        await http.Response.Body.FlushAsync(http.RequestAborted);
                    }
                }
            }
            catch (OperationCanceledException) when (http.RequestAborted.IsCancellationRequested)
            {
                // The client went away, as TypedResults.Ok takes it.
            }
            finally
            {
                await json.CompleteAsync();
            }
        }
    }
}
