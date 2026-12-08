using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Bigarr.Api.Features.Library;
using Bigarr.Api.Features.Library.Semantic;
using Bigarr.Api.Features.Movies;
using Bigarr.Api.Features.Quality;
using Bigarr.Api.Features.Server.Tasks;
using Bigarr.Api.Tests.Auth;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Bigarr.Api.Tests.Library;

public sealed class SemanticRankingTests
{
    [Fact]
    public void Only_what_stands_out_from_the_library_is_returned_best_first()
    {
        var scores = Enumerable.Repeat(0.77f, 100).ToArray();
        for (var i = 0; i < scores.Length; i++)
        {
            scores[i] += (i % 7) * 0.002f;
        }

        scores[42] = 0.87f;
        scores[7] = 0.85f;

        Assert.Equal([42, 7], SemanticRanking.Standouts(scores, 3.0));
    }

    [Fact]
    public void A_query_that_matches_nothing_in_particular_returns_nothing()
    {
        var scores = Enumerable.Range(0, 100).Select(i => 0.77f + ((i % 10) * 0.003f)).ToArray();

        Assert.Empty(SemanticRanking.Standouts(scores, 3.0));
        Assert.Empty(SemanticRanking.Standouts(Enumerable.Repeat(0.8f, 20).ToArray(), 3.0));
    }

    [Fact]
    public void A_small_library_lowers_the_bar_it_could_never_reach_and_a_tiny_one_gets_nothing()
    {
        // Twelve films: none can be three deviations above the others (√11 ≈ 3.3, and only when all the others tie), yet
        // one plainly stands out.
        float[] twelve = [0.70f, 0.71f, 0.90f, 0.70f, 0.72f, 0.69f, 0.71f, 0.73f, 0.70f, 0.72f, 0.71f, 0.70f];
        Assert.Equal([2], SemanticRanking.Standouts(twelve, 3.0));

        // Three: whichever is best would stand out.
        Assert.Empty(SemanticRanking.Standouts([0.70f, 0.71f, 0.90f], 3.0));
    }
}

public sealed class SemanticModelTests
{
    [Fact]
    public void SentencePiece_ids_are_shifted_to_xlm_r_numbers_between_its_start_and_end_marks()
    {
        Assert.Equal([0L, 3, 6, 101, 2], E5Embedder.ModelIds([0, 5, 100]));
        Assert.Equal([0L, 2], E5Embedder.ModelIds([]));
    }

    [Fact]
    public void The_passage_reads_title_year_genres_and_overview()
    {
        Assert.Equal("The Matrix (1999). Action, Science Fiction. A hacker learns the truth.", SemanticIndex.Passage("The Matrix", 1999, ["Action", "Science Fiction"], " A hacker learns the truth. "));
        Assert.Equal("Untitled", SemanticIndex.Passage("Untitled", null, [], null));
    }

    [Fact]
    public void The_saved_index_reads_back_only_under_the_model_that_wrote_it()
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory("bigarr-semantic-").FullName, SemanticFiles.Index);
        SemanticEntry[] entries =
        [
            new(new SemanticKey(LibraryItemKind.Movie, 3), 42UL, [0.6f, 0.8f]),
            new(new SemanticKey(LibraryItemKind.Series, 9), 7UL, [1f, 0f]),
        ];

        SemanticIndexStore.Save(path, "model-a", entries);

        var read = SemanticIndexStore.Load(path, "model-a");
        Assert.Equal(entries.Select(e => (e.Key, e.Hash)), read.Select(e => (e.Key, e.Hash)));
        Assert.Equal([0.6f, 0.8f], read[0].Vector);
        Assert.Empty(SemanticIndexStore.Load(path, "model-b"));

        // Cut short (a crash while another program copied it): ignored, rebuilt by the next pass.
        var bytes = File.ReadAllBytes(path);
        File.WriteAllBytes(path, bytes[..(bytes.Length - 3)]);
        Assert.Empty(SemanticIndexStore.Load(path, "model-a"));
    }
}

/// <summary>
/// The feature end to end on a fake model: a bag of words stands in for e5, and the download writes two small files,
/// or waits, or fails, as a test asks. Nothing leaves the machine.
/// </summary>
public sealed class SemanticSearchTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private const string MatrixQuery = "computer hacker joins insurgents fighting the machines";

    /// <summary>Eleven films of the fixtures beside The Matrix: search by description needs ten to tell what stands out.</summary>
    private static readonly int[] Library = [157336, 27205, 335984, 78, 496243, 194, 129, 693134, 954, 635302, 16320];

    [Fact]
    public async Task Turned_on_it_downloads_reads_the_library_and_finds_films_by_their_overview()
    {
        using var factory = new SemanticApiFactory();
        var client = await SignInAsync(factory);
        var ids = await AddMoviesAsync(client, [603, .. Library]);

        Assert.Equal(SemanticState.Off, (await StatusAsync(client)).State);
        Assert.Empty(await RelatedAsync(client, MatrixQuery));

        var enabled = await client.PostAsync("/api/v1/library/semantic", null);
        Assert.Equal(HttpStatusCode.Accepted, enabled.StatusCode);
        var ready = await WaitForAsync(client, SemanticState.Ready);
        Assert.Equal((12, 12), (ready.Indexed, ready.Total));
        Assert.Equal(ready.TotalBytes, ready.DownloadedBytes);
        Assert.True(File.Exists(Path.Combine(factory.ConfigDirectory, SemanticFiles.Folder, SemanticFiles.Index)));

        var found = await RelatedAsync(client, MatrixQuery);
        Assert.Equal("The Matrix", Assert.Single(found).Title);
        Assert.Equal(ids[603], found[0].Id);

        // Two words are a title: the title search answers them.
        Assert.Empty(await RelatedAsync(client, "computer hacker"));
        Assert.Empty(await RelatedAsync(client, MatrixQuery + "&kind=series"));

        // Turning it on again changes nothing: it is on.
        Assert.Equal(SemanticState.Ready, (await (await client.PostAsync("/api/v1/library/semantic", null)).Content.ReadFromJsonAsync<SemanticStatus>(Json))!.State);
        Assert.Equal(1, factory.Downloader.Downloads);
    }

    [Fact]
    public async Task A_film_added_is_read_on_its_own_and_a_film_deleted_leaves_the_results()
    {
        using var factory = new SemanticApiFactory();
        var client = await SignInAsync(factory);
        await AddMoviesAsync(client, Library);
        await client.PostAsync("/api/v1/library/semantic", null);
        await WaitForAsync(client, SemanticState.Ready);
        Assert.Empty(await RelatedAsync(client, MatrixQuery));

        // The film added event queues a pass.
        var matrix = (await AddMoviesAsync(client, 603))[603];
        await WaitUntilAsync(async () => (await RelatedAsync(client, MatrixQuery)).Count == 1, "the added film read");
        Assert.Equal(12, (await StatusAsync(client)).Indexed);

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/v1/movies/{matrix}")).StatusCode);
        Assert.Empty(await RelatedAsync(client, MatrixQuery));

        // The hourly task's pass drops it from the index too.
        var run = await (await client.PostAsync($"/api/v1/system/tasks/{SemanticIndexJob.JobName}/run", null)).Content.ReadFromJsonAsync<TaskRunResponse>(Json);
        Assert.True(run!.Success, run.Error);
        Assert.Equal(11, (await StatusAsync(client)).Indexed);
    }

    [Fact]
    public async Task Turned_off_during_the_download_it_stops_and_deletes_the_folder()
    {
        using var factory = new SemanticApiFactory();
        var client = await SignInAsync(factory);
        await AddMoviesAsync(client, [603, .. Library]);
        factory.Downloader.Hold = new TaskCompletionSource();

        await client.PostAsync("/api/v1/library/semantic", null);
        await factory.Downloader.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(SemanticState.Downloading, (await StatusAsync(client)).State);

        var off = await (await client.DeleteAsync("/api/v1/library/semantic")).Content.ReadFromJsonAsync<SemanticStatus>(Json);
        Assert.Equal(SemanticState.Off, off!.State);
        var folder = Path.Combine(factory.ConfigDirectory, SemanticFiles.Folder);
        await WaitUntilAsync(() => Task.FromResult(!Directory.Exists(folder)), "the folder deleted");
        Assert.True(factory.Downloader.Cancelled);
        Assert.Equal(SemanticState.Off, (await StatusAsync(client)).State);

        // And on again, from the start.
        factory.Downloader.Hold = null;
        await client.PostAsync("/api/v1/library/semantic", null);
        await WaitForAsync(client, SemanticState.Ready);
        Assert.Single(await RelatedAsync(client, MatrixQuery));
    }

    [Fact]
    public async Task Turned_off_and_straight_on_again_it_starts_from_nothing()
    {
        using var factory = new SemanticApiFactory();
        var client = await SignInAsync(factory);
        await AddMoviesAsync(client, [603, .. Library]);
        await client.PostAsync("/api/v1/library/semantic", null);
        await WaitForAsync(client, SemanticState.Ready);
        Assert.Equal(12, factory.Embedder.Passages);

        // Back to back: the new start is queued behind the turn-off, which must have deleted the folder before it runs.
        await client.DeleteAsync("/api/v1/library/semantic");
        await client.PostAsync("/api/v1/library/semantic", null);
        var ready = await WaitForAsync(client, SemanticState.Ready);

        Assert.Equal(12, ready.Indexed);
        Assert.Equal(2, factory.Downloader.Downloads);
        // Every film read again: the index saved before the turn-off was not reused.
        Assert.Equal(24, factory.Embedder.Passages);
        // And the folder deleted by the turn-off is not the one the new start filled.
        var folder = Path.Combine(factory.ConfigDirectory, SemanticFiles.Folder);
        Assert.True(File.Exists(Path.Combine(folder, SemanticFiles.Model)));
        Assert.True(File.Exists(Path.Combine(folder, SemanticFiles.Tokenizer)));
        Assert.True(File.Exists(Path.Combine(folder, SemanticFiles.Index)));
        Assert.Single(await RelatedAsync(client, MatrixQuery));
    }

    [Fact]
    public async Task A_failed_download_says_why_and_turning_it_on_again_retries()
    {
        using var factory = new SemanticApiFactory();
        var client = await SignInAsync(factory);
        await AddMoviesAsync(client, [603, .. Library]);
        factory.Downloader.Failure = new HttpRequestException("Response status code does not indicate success: 503 (Service Unavailable).");

        await client.PostAsync("/api/v1/library/semantic", null);
        var failed = await WaitForAsync(client, SemanticState.Failed);
        Assert.StartsWith("The model could not be downloaded", failed.Error);
        Assert.Empty(await RelatedAsync(client, MatrixQuery));

        factory.Downloader.Failure = null;
        await client.PostAsync("/api/v1/library/semantic", null);
        var ready = await WaitForAsync(client, SemanticState.Ready);
        Assert.Null(ready.Error);
    }

    [Fact]
    public async Task After_a_restart_the_model_and_the_index_are_loaded_from_disk()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"bigarr-api-test-{Guid.NewGuid():N}");
        using (var first = new SemanticApiFactory(directory, deleteOnDispose: false))
        {
            var client = await SignInAsync(first);
            await AddMoviesAsync(client, [603, .. Library]);
            await client.PostAsync("/api/v1/library/semantic", null);
            await WaitForAsync(client, SemanticState.Ready);
        }

        using var second = new SemanticApiFactory(directory, deleteOnDispose: true);
        var again = await SignInAsync(second);
        var ready = await WaitForAsync(again, SemanticState.Ready);
        Assert.Equal(12, ready.Indexed);
        Assert.Equal(0, second.Downloader.Downloads);
        Assert.Equal(0, second.Embedder.Passages);
        Assert.Single(await RelatedAsync(again, MatrixQuery));
    }

    private static async Task<HttpClient> SignInAsync(BigarrApiFactory factory)
    {
        var client = factory.CreateClientWithCookies();
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { username = BigarrApiFactory.AdminUsername, password = BigarrApiFactory.AdminPassword });
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        return client;
    }

    private static async Task<Dictionary<int, int>> AddMoviesAsync(HttpClient client, params int[] tmdbIds)
    {
        var profiles = await client.GetFromJsonAsync<List<QualityProfileSummary>>("/api/v1/qualityprofiles", Json);
        var profileId = profiles!.Single(p => p.Name == QualitySeeder.HdProfileName).Id;
        var roots = await client.GetFromJsonAsync<List<RootFolderResponse>>("/api/v1/rootfolders", Json);
        var rootId = roots!.FirstOrDefault()?.Id
            ?? (await (await client.PostAsJsonAsync("/api/v1/rootfolders", new AddRootFolderRequest(Directory.CreateTempSubdirectory("bigarr-semantic-").FullName))).Content.ReadFromJsonAsync<RootFolderResponse>(Json))!.Id;
        var ids = new Dictionary<int, int>();
        foreach (var tmdbId in tmdbIds)
        {
            var added = await client.PostAsJsonAsync("/api/v1/movies", new AddMovieRequest(tmdbId, profileId, rootId));
            Assert.Equal(HttpStatusCode.Created, added.StatusCode);
            ids[tmdbId] = (await added.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("id").GetInt32();
        }

        return ids;
    }

    private static async Task<SemanticStatus> StatusAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<SemanticStatus>("/api/v1/library/semantic", Json))!;

    private static async Task<List<LibrarySearchResult>> RelatedAsync(HttpClient client, string term) =>
        (await client.GetFromJsonAsync<LibrarySearchResponse>("/api/v1/library/search/related?term=" + term.Replace(" ", "%20", StringComparison.Ordinal), Json))!.Items;

    private static async Task<SemanticStatus> WaitForAsync(HttpClient client, SemanticState state)
    {
        SemanticStatus status = null!;
        await WaitUntilAsync(async () => (status = await StatusAsync(client)).State == state, $"search by description {state}");
        return status;
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> probe, string what)
    {
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (!await probe())
        {
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(20), $"Timed out waiting for {what}");
            await Task.Delay(25);
        }
    }
}

public sealed class SemanticApiFactory(string? configDirectory = null, bool deleteOnDispose = true)
    : BigarrApiFactory(configDirectory, new Dictionary<string, string> { ["Bigarr:Semantic:EventDelay"] = "00:00:00.050" }, deleteOnDispose)
{
    public FakeModelDownloader Downloader { get; } = new();

    public BagOfWordsEmbedder Embedder { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IModelDownloader>();
            services.AddSingleton<IModelDownloader>(Downloader);
            services.RemoveAll<ITextEmbedderLoader>();
            services.AddSingleton<ITextEmbedderLoader>(new FakeLoader(Embedder));
        });
    }

    private sealed class FakeLoader(BagOfWordsEmbedder embedder) : ITextEmbedderLoader
    {
        public ITextEmbedder Load(string directory) => embedder;
    }
}

/// <summary>Writes the model's two files, after <see cref="Hold"/> when set, or throws <see cref="Failure"/>.</summary>
public sealed class FakeModelDownloader : IModelDownloader
{
    private int _downloads;

    public long TotalBytes => 20;

    public int Downloads => _downloads;

    public TaskCompletionSource? Hold { get; set; }

    public Exception? Failure { get; set; }

    public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public bool Cancelled { get; private set; }

    public bool IsInstalled(string directory) =>
        File.Exists(Path.Combine(directory, SemanticFiles.Model)) && File.Exists(Path.Combine(directory, SemanticFiles.Tokenizer));

    public async Task DownloadAsync(string directory, IProgress<long> progress, CancellationToken ct)
    {
        Interlocked.Increment(ref _downloads);
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(Path.Combine(directory, SemanticFiles.Model + ".part"), "half", ct);
        progress.Report(10);
        Started.TrySetResult();
        if (Hold is { } hold)
        {
            try
            {
                await hold.Task.WaitAsync(ct);
            }
            catch (OperationCanceledException)
            {
                Cancelled = true;
                throw;
            }
        }

        if (Failure is { } failure)
        {
            throw failure;
        }

        File.Move(Path.Combine(directory, SemanticFiles.Model + ".part"), Path.Combine(directory, SemanticFiles.Model), overwrite: true);
        await File.WriteAllTextAsync(Path.Combine(directory, SemanticFiles.Tokenizer), "tokens", ct);
        progress.Report(20);
    }
}

/// <summary>Words hashed into 256 buckets: texts sharing words are close, which is all the tests need of a model.</summary>
public sealed class BagOfWordsEmbedder : ITextEmbedder
{
    private static readonly HashSet<string> Stop = ["the", "a", "an", "of", "and", "to", "who", "in", "on", "by", "is", "his", "her", "with", "for", "that"];

    private int _passages;

    public string ModelId => "bag-of-words";

    public int Passages => _passages;

    public float[] EmbedQuery(string text) => Embed(text);

    public float[] EmbedPassage(string text)
    {
        Interlocked.Increment(ref _passages);
        return Embed(text);
    }

    private static float[] Embed(string text)
    {
        var vector = new float[256];
        foreach (var word in LibraryTitleQuery.Normalize(text).Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!Stop.Contains(word))
            {
                // Stems so "hacker" meets "hackers": the first five letters.
                var stem = word.Length > 5 ? word[..5] : word;
                vector[Bucket(stem)] += 1;
            }
        }

        return Vectors.Normalize(vector);
    }

    /// <summary>FNV-1a: the same bucket in every process, so an index saved before a restart still matches.</summary>
    private static int Bucket(string word)
    {
        var hash = 2166136261u;
        foreach (var c in word)
        {
            hash = (hash ^ c) * 16777619u;
        }

        return (int)(hash % 256);
    }

    public void Dispose()
    {
        // Shared by the tests: nothing to release.
    }
}
