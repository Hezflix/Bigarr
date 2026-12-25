using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Bigarr.Api.Infrastructure.Http;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Api.Tests.Auth;
using Bigarr.Api.Tests.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Bigarr.Api.Tests.Compat.CompatTestHelpers;

namespace Bigarr.Api.Tests.Hosting;

/// <summary>The two library lists carry a tag, answer 304 while nothing changed, and never let a refused request near a cached copy.</summary>
public sealed class RevalidatedJsonTests(BigarrApiFactory factory) : IClassFixture<BigarrApiFactory>
{
    public static TheoryData<string> Lists => ["/api/v1/movies", "/api/v1/series"];

    [Theory]
    [MemberData(nameof(Lists))]
    public async Task An_unchanged_list_is_a_304_with_the_same_headers_and_no_body(string url)
    {
        var session = await SessionAsync(factory);
        var first = await GetAsync(session, url, null, "br");
        var tag = AssertTagged(first, HttpStatusCode.OK);
        Assert.Equal("application/json; charset=utf-8", first.Content.Headers.ContentType!.ToString());
        Assert.Equal("br", Assert.Single(first.Content.Headers.ContentEncoding));

        var second = await GetAsync(session, url, tag, "br");
        Assert.Equal(tag, AssertTagged(second, HttpStatusCode.NotModified));
        Assert.Empty(second.Content.Headers.ContentEncoding);
        Assert.Null(second.Content.Headers.ContentType);
        Assert.Empty(await second.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task The_tag_is_the_same_for_every_encoding_of_the_same_list()
    {
        var session = await SessionAsync(factory);
        var plain = await GetAsync(session, "/api/v1/movies", null);
        var gzip = await GetAsync(session, "/api/v1/movies", null, "gzip");
        await using var unzipped = new GZipStream(await gzip.Content.ReadAsStreamAsync(), CompressionMode.Decompress);

        Assert.Equal(AssertTagged(plain, HttpStatusCode.OK), AssertTagged(gzip, HttpStatusCode.OK));
        Assert.Equal(await plain.Content.ReadAsStringAsync(), await new StreamReader(unzipped).ReadToEndAsync());
    }

    [Theory]
    [InlineData("{tag}", true)]
    [InlineData("{strong}", true)] // a proxy that drops the W/
    [InlineData("\"other\", W/\"another\", {tag}", true)]
    [InlineData("*", true)]
    [InlineData("\"other\"", false)]
    [InlineData("W/\"other\", \"another\"", false)]
    [InlineData("{suffixed}", false)] // a proxy that marks its own encoding: a full answer, never a wrong 304
    [InlineData("not a tag", false)]
    [InlineData("", false)]
    public async Task If_none_match_is_compared_weakly_over_the_whole_list(string pattern, bool unchanged)
    {
        var session = await SessionAsync(factory);
        var tag = AssertTagged(await GetAsync(session, "/api/v1/movies", null), HttpStatusCode.OK);
        var header = pattern.Replace("{tag}", tag, StringComparison.Ordinal)
            .Replace("{strong}", tag[2..], StringComparison.Ordinal)
            .Replace("{suffixed}", tag[..^1] + "-gzip\"", StringComparison.Ordinal);

        var response = await GetAsync(session, "/api/v1/movies", header);

        Assert.Equal(tag, AssertTagged(response, unchanged ? HttpStatusCode.NotModified : HttpStatusCode.OK));
    }

    [Fact]
    public async Task A_changed_film_changes_the_tag_and_comes_back_in_full()
    {
        var session = await SessionAsync(factory);
        await EditAsync(db => TestData.SeedMovieAsync(db, tmdbId: 900_001));
        var before = AssertTagged(await GetAsync(session, "/api/v1/movies", null), HttpStatusCode.OK);

        await EditAsync(async db => (await db.Movies.SingleAsync(m => m.TmdbId == 900_001)).Title = "After");
        var response = await GetAsync(session, "/api/v1/movies", before);

        Assert.NotEqual(before, AssertTagged(response, HttpStatusCode.OK));
        Assert.Contains("\"title\":\"After\"", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Lists))]
    public async Task Whoever_may_not_read_the_list_gets_no_304_and_no_tag(string url)
    {
        var session = await SessionAsync(factory);
        var tag = AssertTagged(await GetAsync(session, url, null), HttpStatusCode.OK);
        var (compatKey, _) = await KeyClientAsync(factory, session, $"revalidation{url.Replace('/', '-')}", "default", header: true);

        foreach (var known in new[] { tag, "*" })
        {
            AssertUntagged(await GetAsync(factory.CreateAnonymousClient(), url, known), HttpStatusCode.Unauthorized);
            AssertUntagged(await GetAsync(compatKey, url, known), HttpStatusCode.Forbidden);
        }

        (await session.PostAsync("/api/v1/auth/logout", null)).EnsureSuccessStatusCode();
        AssertUntagged(await GetAsync(session, url, tag), HttpStatusCode.Unauthorized);
    }

    [Theory]
    [MemberData(nameof(Lists))]
    public async Task Other_methods_and_other_routes_are_left_alone(string url)
    {
        var session = await SessionAsync(factory);
        // HEAD is not mapped, tagged or not.
        using var head = new HttpRequestMessage(HttpMethod.Head, url);
        AssertUntagged(await session.SendAsync(head), HttpStatusCode.NotFound);
        AssertUntagged(await GetAsync(session, url + "/999999", "*"), HttpStatusCode.NotFound);
        AssertUntagged(await GetAsync(session, "/api/v1/tags", "*"), HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_list_of_many_blocks_is_the_same_body_as_without_the_tag()
    {
        await using var app = await HostAsync();
        var client = app.GetTestClient();
        var expected = await client.GetByteArrayAsync("/plain");
        Assert.True(expected.Length > 1_000_000);

        var tagged = await client.GetAsync("/tagged");

        var tag = AssertTagged(tagged, HttpStatusCode.OK);
        Assert.Equal(expected, await tagged.Content.ReadAsByteArrayAsync());
        AssertTagged(await GetAsync(client, "/tagged", tag), HttpStatusCode.NotModified);
    }

    [Theory]
    [InlineData("/problem", HttpStatusCode.Conflict)]
    [InlineData("/throws", HttpStatusCode.InternalServerError)]
    [InlineData("/unwritable", HttpStatusCode.InternalServerError)]
    public async Task An_error_carries_no_tag(string url, HttpStatusCode status)
    {
        await using var app = await HostAsync();
        AssertUntagged(await GetAsync(app.GetTestClient(), url, "*"), status);
    }

    [Fact]
    public async Task A_client_that_leaves_mid_download_gets_the_whole_list_the_next_time()
    {
        await using var app = await HostAsync();
        var client = app.GetTestClient();
        using (var dropped = await client.GetAsync("/tagged", HttpCompletionOption.ResponseHeadersRead))
        {
            var start = new byte[1000];
            await (await dropped.Content.ReadAsStreamAsync()).ReadExactlyAsync(start);
        }

        Assert.Equal(await client.GetByteArrayAsync("/plain"), await client.GetByteArrayAsync("/tagged"));
    }

    /// <summary>The filter alone on a small host: a body of several blocks, and the answers the lists only give when something breaks.</summary>
    private static async Task<WebApplication> HostAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddProblemDetails();
        var app = builder.Build();
        app.UseExceptionHandler();
        var rows = Enumerable.Range(0, 20_000).Select(i => new Row(i, $"Film nº {i} <&> \"é\"", i % 3 == 0 ? null : i / 7d)).ToList();
        app.MapGet("/plain", () => TypedResults.Ok(rows));
        app.MapGet("/tagged", () => TypedResults.Ok(rows)).WithRevalidation();
        app.MapGet("/problem", () => TypedResults.Problem("No.", statusCode: StatusCodes.Status409Conflict)).WithRevalidation();
        app.MapGet("/throws", IResult () => throw new InvalidOperationException("The query failed.")).WithRevalidation();
        app.MapGet("/unwritable", () => TypedResults.Ok(rows.Select(r => r.Id < 15_000 ? r : throw new InvalidOperationException("Halfway.")))).WithRevalidation();
        await app.StartAsync();
        return app;
    }

    private sealed record Row(int Id, string Title, double? Rating);

    private async Task EditAsync(Func<BigarrDbContext, Task> edit)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BigarrDbContext>();
        await edit(db);
        await db.SaveChangesAsync();
    }

    private static async Task<HttpResponseMessage> GetAsync(HttpClient client, string url, string? ifNoneMatch, string? acceptEncoding = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (ifNoneMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-None-Match", ifNoneMatch);
        }

        if (acceptEncoding is not null)
        {
            request.Headers.AcceptEncoding.ParseAdd(acceptEncoding);
        }

        return await client.SendAsync(request);
    }

    private static string AssertTagged(HttpResponseMessage response, HttpStatusCode status)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(CacheControlHeaderValue.Parse("private, no-cache"), response.Headers.CacheControl);
        Assert.Equal(["Accept-Encoding", "Cookie", "X-Api-Key"], response.Headers.Vary);
        Assert.True(response.Headers.ETag!.IsWeak);
        return response.Headers.ETag.ToString();
    }

    private static void AssertUntagged(HttpResponseMessage response, HttpStatusCode status)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Null(response.Headers.ETag);
        Assert.DoesNotContain("Cookie", response.Headers.Vary);
    }
}
