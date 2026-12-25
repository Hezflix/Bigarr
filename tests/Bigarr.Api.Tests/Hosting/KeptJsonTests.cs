using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using Bigarr.Api.Infrastructure.Http;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Bigarr.Api.Tests.Hosting;

/// <summary>A kept answer is, for any client, the one <c>TypedResults.Ok</c> gives through the app's own compression.</summary>
public sealed class KeptJsonTests : IAsyncLifetime
{
    private static readonly List<string> Value = [.. Enumerable.Range(0, 20_000).Select(i => $"Amélie {i}")];

    private KeptJson<List<string>> _kept = null!;
    private WebApplication _app = null!;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddBigarrResponseCompression();
        _app = builder.Build();
        _kept = new(JsonSerializer.SerializeToUtf8Bytes(Value, _app.Services.GetRequiredService<IOptions<JsonOptions>>().Value.SerializerOptions));
        _app.UseBigarrResponseCompression();
        _app.MapGet("/api/ok", () => TypedResults.Ok(Value));
        _app.MapGet("/api/kept", () => _kept);
        await _app.StartAsync();
    }

    public async Task DisposeAsync() => await _app.DisposeAsync();

    [Theory]
    [InlineData(null, null)]
    [InlineData("br", "br")]
    [InlineData("gzip", "gzip")]
    [InlineData("gzip, deflate, br, zstd", "br")]
    [InlineData("GZIP", "gzip")]
    [InlineData("br;q=0.5, gzip", "gzip")]
    [InlineData("br;q=0, gzip;q=0.1", "gzip")]
    [InlineData("br;q=0, gzip;q=0", null)]
    [InlineData("*", "br")]
    [InlineData("*;q=0", null)]
    [InlineData("identity", null)]
    [InlineData("identity, br;q=0.1", null)]
    [InlineData("identity;q=0.1, gzip;q=0.5", "gzip")]
    [InlineData("deflate", null)]
    [InlineData("not a valid;;header", null)]
    public async Task Every_client_gets_the_encoding_and_the_body_it_got(string? accept, string? encoding)
    {
        var ok = await GetAsync("/api/ok", accept);

        // Twice: made, then kept.
        foreach (var _ in new[] { 1, 2 })
        {
            var kept = await GetAsync("/api/kept", accept);

            Assert.Equal(ok.StatusCode, kept.StatusCode);
            Assert.Equal(ok.Content.Headers.ContentType, kept.Content.Headers.ContentType);
            Assert.Equal(encoding, ok.Content.Headers.ContentEncoding.SingleOrDefault());
            Assert.Equal(encoding, kept.Content.Headers.ContentEncoding.SingleOrDefault());
            Assert.Equal(ok.Headers.Vary, kept.Headers.Vary);
            Assert.Equal((await kept.Content.ReadAsByteArrayAsync()).Length, kept.Content.Headers.ContentLength);
            Assert.Equal(await DecodeAsync(ok), await DecodeAsync(kept));
        }
    }

    [Fact]
    public async Task Head_is_refused_as_before()
    {
        foreach (var path in new[] { "/api/ok", "/api/kept" })
        {
            using var request = new HttpRequestMessage(HttpMethod.Head, path);
            Assert.Equal(HttpStatusCode.MethodNotAllowed, (await _app.GetTestClient().SendAsync(request)).StatusCode);
        }
    }

    [Fact]
    public async Task First_requests_at_once_and_one_that_leaves_all_end_well()
    {
        using var gone = new CancellationTokenSource();
        await gone.CancelAsync();
        var http = new DefaultHttpContext { RequestServices = _app.Services, RequestAborted = gone.Token };
        http.Request.Headers.AcceptEncoding = "br";
        await _kept.ExecuteAsync(http);

        var bodies = await Task.WhenAll(Enumerable.Range(0, 8).Select(async i => await DecodeAsync(await GetAsync("/api/kept", i % 2 == 0 ? "br" : "gzip"))));

        Assert.All(bodies, b => Assert.Equal(Encoding.UTF8.GetString(_kept.Json.Span), b));
    }

    [Fact]
    public void The_contract_is_the_same()
    {
        var endpoints = ((IEndpointRouteBuilder)_app).DataSources.SelectMany(s => s.Endpoints).Cast<RouteEndpoint>().ToDictionary(e => e.RoutePattern.RawText!);
        var ok = endpoints["/api/ok"].Metadata;
        var kept = endpoints["/api/kept"].Metadata;

        var produced = Assert.Single(kept.OfType<IProducesResponseTypeMetadata>());
        var expected = Assert.Single(ok.OfType<IProducesResponseTypeMetadata>());
        Assert.Equal((expected.Type, expected.StatusCode, string.Join(',', expected.ContentTypes)), (produced.Type, produced.StatusCode, string.Join(',', produced.ContentTypes)));
        Assert.NotNull(kept.GetMetadata<IDisableCookieRedirectMetadata>());
    }

    private async Task<HttpResponseMessage> GetAsync(string path, string? accept)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (accept is not null)
        {
            request.Headers.TryAddWithoutValidation("Accept-Encoding", accept);
        }

        return await _app.GetTestClient().SendAsync(request);
    }

    private static async Task<string> DecodeAsync(HttpResponseMessage response)
    {
        await using var body = new MemoryStream(await response.Content.ReadAsByteArrayAsync());
        await using Stream decoded = response.Content.Headers.ContentEncoding.SingleOrDefault() switch
        {
            "br" => new BrotliStream(body, CompressionMode.Decompress),
            "gzip" => new GZipStream(body, CompressionMode.Decompress),
            _ => body,
        };
        using var reader = new StreamReader(decoded);
        return await reader.ReadToEndAsync();
    }
}
