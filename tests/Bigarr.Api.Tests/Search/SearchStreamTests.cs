using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Bigarr.Api.Features.Indexers;
using Bigarr.Api.Features.Library;
using Bigarr.Api.Features.Movies;
using Bigarr.Api.Features.Search;
using Bigarr.Api.Infrastructure.Indexers;
using Bigarr.Api.Infrastructure.Indexers.Torznab;
using Bigarr.Api.Tests.Auth;
using Bigarr.Api.Tests.Indexers;
using Bigarr.Domain.Indexers;
using Bigarr.Domain.Tv;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using static Bigarr.Api.Tests.Import.ImportTestHelpers;

namespace Bigarr.Api.Tests.Search;

/// <summary>A search that does not wait for its slowest indexer, and what is kept of an indexer that fails half way.</summary>
public sealed class SearchStreamTests
{
    /// <summary>Answers like an indexer; the path <c>/slow</c> waits for the test, or for the caller to give up.</summary>
    private sealed class GatedHandler : HttpMessageHandler
    {
        private readonly List<string> _searches = [];

        public TaskCompletionSource Gate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource GaveUp { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public List<string> Searches
        {
            get
            {
                lock (_searches)
                {
                    return [.. _searches.Order()];
                }
            }
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.Query.Contains("t=caps", StringComparison.Ordinal))
            {
                return StubHttpHandler.Xml(TorznabRecorded.Caps);
            }

            var path = request.RequestUri.AbsolutePath;
            lock (_searches)
            {
                _searches.Add(path);
            }

            if (path.StartsWith("/slow", StringComparison.Ordinal))
            {
                try
                {
                    await Gate.Task.WaitAsync(cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    GaveUp.TrySetResult();
                    throw;
                }
            }

            return path.StartsWith("/down", StringComparison.Ordinal) ? new HttpResponseMessage(HttpStatusCode.InternalServerError) : StubHttpHandler.Xml(TorznabRecorded.Feed);
        }
    }

    private sealed class GatedFactory(GatedHandler handler) : BigarrApiFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services => services.AddHttpClient(TorznabClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => handler));
        }
    }

    [Fact]
    public async Task What_the_quick_indexers_found_comes_first_and_the_complete_answer_is_the_same_as_without_the_stream()
    {
        var handler = new GatedHandler();
        using var app = new GatedFactory(handler);
        var (client, movieId) = await SetupAsync(app, "slow", "quick", "down");

        using var response = await client.GetAsync($"/api/v1/search/stream?movieId={movieId}", HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/x-ndjson", response.Content.Headers.ContentType!.MediaType);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync());

        var first = await ReadAsync(reader);
        Assert.Equal(["slow", "quick", "down"], first.Waiting);
        Assert.Empty(first.Releases);

        // The quick one and the failed one may come on one line or on two; the slow one is still being asked.
        var shown = new List<ReleaseResponse>();
        var errors = new List<string>();
        SearchProgressResponse line;
        do
        {
            line = await ReadAsync(reader);
            Assert.Null(line.Result);
            Assert.Contains("slow", line.Waiting);
            line.Releases.ForEach(r => shown.Insert(r.Index, r.Release));
            errors.AddRange(line.IndexerErrors.Select(e => e.Indexer));
        }
        while (line.Waiting.Count > 1);
        Assert.Equal(["quick", "quick"], shown.Select(r => r.Indexer));
        Assert.Equal(["down"], errors);

        handler.Gate.SetResult();
        var last = await ReadAsync(reader);
        Assert.Empty(last.Waiting);
        Assert.Null(await reader.ReadLineAsync());
        Assert.Equal(["/down/api", "/quick/api", "/slow/api"], handler.Searches);

        // The down indexer is paused by now, which only changes its message.
        var plain = (await client.GetFromJsonAsync<SearchResponse>($"/api/v1/search?movieId={movieId}", Json))!;
        Assert.Equal(4, plain.Releases.Count);
        Assert.Equal(JsonSerializer.Serialize(plain.Releases, Json), JsonSerializer.Serialize(last.Result!.Releases, Json));
        Assert.Equal((plain.IndexersQueried, plain.Query), (last.Result.IndexersQueried, last.Result.Query));
        Assert.Equal(plain.IndexerErrors.Select(e => e.Indexer), last.Result.IndexerErrors.Select(e => e.Indexer));
    }

    [Theory]
    [InlineData("br")]
    [InlineData("gzip")]
    public async Task A_compressed_search_still_sends_each_line_at_once(string encoding)
    {
        var handler = new GatedHandler();
        using var app = new GatedFactory(handler);
        var (client, movieId) = await SetupAsync(app, "slow", "quick");
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/search/stream?movieId={movieId}");
        request.Headers.AcceptEncoding.ParseAdd(encoding);

        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(encoding, Assert.Single(response.Content.Headers.ContentEncoding));
        var body = await response.Content.ReadAsStreamAsync();
        await using Stream plain = encoding == "br" ? new BrotliStream(body, CompressionMode.Decompress) : new GZipStream(body, CompressionMode.Decompress);
        using var reader = new StreamReader(plain);

        // Both read while the slow indexer has not answered.
        Assert.Equal(["slow", "quick"], (await ReadAsync(reader)).Waiting);
        Assert.Equal(2, (await ReadAsync(reader)).Releases.Count);

        handler.Gate.SetResult();
        Assert.Equal(4, (await ReadAsync(reader)).Result!.Releases.Count);
    }

    [Fact]
    public async Task Leaving_the_page_stops_the_requests_still_running()
    {
        var handler = new GatedHandler();
        using var app = new GatedFactory(handler);
        var (client, movieId) = await SetupAsync(app, "slow", "quick");

        using (var response = await client.GetAsync($"/api/v1/search/stream?movieId={movieId}", HttpCompletionOption.ResponseHeadersRead))
        {
            using var reader = new StreamReader(await response.Content.ReadAsStreamAsync());
            await ReadAsync(reader);
            await ReadAsync(reader);
        }

        await handler.GaveUp.Task.WaitAsync(TimeSpan.FromSeconds(20));
    }

    [Fact]
    public async Task A_search_that_cannot_start_is_refused_as_without_the_stream()
    {
        using var app = new GatedFactory(new GatedHandler());
        var (client, movieId) = await SetupAsync(app);

        foreach (var search in new[] { $"movieId={movieId}", "movieId=999999", "movieId=0", $"movieId={movieId}&query={new string('x', SearchEndpoints.MaxQueryLength + 1)}" })
        {
            var plain = await client.GetAsync($"/api/v1/search?{search}");
            var stream = await client.GetAsync($"/api/v1/search/stream?{search}");
            Assert.False(plain.IsSuccessStatusCode);
            Assert.Equal(plain.StatusCode, stream.StatusCode);
            Assert.Equal("application/problem+json", stream.Content.Headers.ContentType!.MediaType);
        }
    }

    [Theory]
    [InlineData(true)] // the 90 s deadline cancels the query
    [InlineData(false)]
    public async Task An_indexer_that_fails_half_way_keeps_what_it_found_only_when_asked_to(bool deadline)
    {
        var error = deadline ? new OperationCanceledException() : (Exception)new IndexerException(IndexerFailureKind.ServerError, "boom");
        var found = new ReleaseInfo { Guid = "g", Title = "t", IndexerName = "Flaky" };

        var kept = Assert.Single(await IndexerQueries.RunKeepingFoundAsync([new Indexer { Id = 1, Name = "Flaky" }], (_, answered, _) =>
        {
            answered([found]);
            answered([found]);
            throw error;
        }, CancellationToken.None));
        Assert.Equal([found], kept.Releases);
        Assert.Equal(deadline ? IndexerFailureKind.Unreachable : IndexerFailureKind.ServerError, kept.Error!.Kind);

        var dropped = Assert.Single(await IndexerQueries.RunAsync([new Indexer { Id = 1, Name = "Flaky" }], (_, _) => throw error, CancellationToken.None));
        Assert.Empty(dropped.Releases);
        Assert.Equal(kept.Error.Message, dropped.Error!.Message);
    }

    [Fact]
    public async Task A_series_search_keeps_the_first_answers_for_the_user_and_drops_them_for_the_automatic_search()
    {
        var indexer = new Indexer { Id = 1, Name = "Flaky", Implementation = IndexerImplementation.Torznab, BaseUrl = "http://flaky:9696", RateLimitSeconds = 0 };
        List<SeriesSearchCriteria> criteria = [.. new[] { 1, 2 }.Select(season => new SeriesSearchCriteria("Show", 1, null, null, SeriesType.Standard, []) { SeasonNumber = season })];

        foreach (var keepFound in new[] { true, false })
        {
            var searches = 0;
            var handler = new StubHttpHandler(request => request.RequestUri!.Query.Contains("t=caps", StringComparison.Ordinal) ? StubHttpHandler.Xml(TorznabRecorded.Caps)
                : ++searches == 1 ? StubHttpHandler.Xml(TorznabRecorded.Feed)
                : new HttpResponseMessage(HttpStatusCode.InternalServerError));
            var client = new TorznabClient(new StubHttpClientFactory(handler), TimeProvider.System, NullLogger<TorznabClient>.Instance);
            var gateway = new IndexerGateway([client], TimeProvider.System, NullLogger<IndexerGateway>.Instance);

            var (releases, results) = await WholeSeriesSearch.QueryAsync([indexer], criteria, gateway, CancellationToken.None, keepFound);

            Assert.Equal(keepFound ? 2 : 0, releases.Count);
            Assert.NotNull(Assert.Single(results).Error);
            Assert.False(gateway.Status(indexer.Id).Healthy);
            Assert.Equal(2, searches);
        }
    }

    private static async Task<SearchProgressResponse> ReadAsync(StreamReader reader) =>
        JsonSerializer.Deserialize<SearchProgressResponse>((await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(20)))!, Json)!;

    private static async Task<(HttpClient Client, int MovieId)> SetupAsync(GatedFactory app, params string[] indexers)
    {
        var client = await ClientAsync(app);
        var (hd, _) = await ProfilesAsync(client);
        var root = await client.PostAsJsonAsync("/api/v1/rootfolders", new AddRootFolderRequest(Directory.CreateTempSubdirectory("bigarr-stream-").FullName));
        var rootId = (await root.Content.ReadFromJsonAsync<RootFolderResponse>(Json))!.Id;
        var movie = await client.PostAsJsonAsync("/api/v1/movies", new AddMovieRequest(603, hd, rootId)); // The Matrix
        Assert.Equal(HttpStatusCode.Created, movie.StatusCode);
        foreach (var name in indexers)
        {
            var added = await client.PostAsJsonAsync("/api/v1/indexers", new IndexerRequest(name, IndexerImplementation.Torznab, BaseUrl: $"http://indexer.invalid/{name}", RateLimitSeconds: 0), Json);
            Assert.Equal(HttpStatusCode.Created, added.StatusCode);
        }

        return (client, (await movie.Content.ReadFromJsonAsync<MovieResponse>(Json))!.Id);
    }
}
