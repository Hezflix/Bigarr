using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Bigarr.Api.Features.Indexers;
using Bigarr.Api.Features.Movies;
using Bigarr.Api.Features.Search;
using Bigarr.Api.Infrastructure.Indexers.Mock;
using Bigarr.Api.Tests.Auth;
using Bigarr.Domain.Acquisition;
using Bigarr.Domain.Indexers;
using Bigarr.Domain.Movies;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using static Bigarr.Api.Tests.Import.ImportTestHelpers;

namespace Bigarr.Api.Tests.Search;

/// <summary>The rows of a film search sent back to be judged: the verdicts of a new search, without one.</summary>
public sealed class JudgeSearchRowsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("bigarr-judge-").FullName;
    private readonly CountingIndexer _indexer = new();

    public void Dispose() => TryDelete(_root);

    [Fact]
    public async Task Rows_are_judged_as_a_new_search_would_after_a_grab_a_removal_an_import_and_a_new_version()
    {
        using var app = new JudgeFactory(_indexer);
        var client = await ClientAsync(app);
        var (hd, _) = await ProfilesAsync(client);
        var root = await AddRootAsync(client, _root);
        var movie = await AddMovieAsync(client, 603, hd, root.Id); // The Matrix
        var version = movie.Versions.Single();
        await AddMockIndexerAsync(client, "Judge idx");
        await AddMockClientAsync(client, "Judge qbt");

        var rows = (await SearchAsync(client, movie.Id)).Releases;
        var first = await SameAsSearchAsync(client, movie.Id, rows);

        // Titles that are not the film's: only the ids the indexer attached say so.
        Assert.True(Of(first, rows, CountingIndexer.ByTmdb).MatchesMovie);
        Assert.True(Of(first, rows, CountingIndexer.ByImdb).MatchesMovie);
        Assert.False(Of(first, rows, CountingIndexer.OtherFilm).MatchesMovie);

        // Grabbed: a download is active for the version, and the row says it was picked.
        var remux = rows.Single(r => r.Title.Contains("1080p.BluRay.REMUX", StringComparison.Ordinal)).Title;
        var grab = await GrabAsync(client, rows.Single(r => r.Title == remux), version.Id);
        var grabbed = await SameAsSearchAsync(client, movie.Id, rows);
        Assert.Equal(ReleasePickKind.Downloading, Assert.Single(Of(grabbed, rows, remux).Picks).Kind);
        Assert.All(grabbed.Rows, r => Assert.Contains(r.Versions.Single().Rejections, x => x.Reason.Contains("already active", StringComparison.Ordinal)));

        // Removed from the queue and blocklisted: only that release stays refused.
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/v1/queue/{grab.GrabId}?removeFromClient=true&deleteFiles=true&blocklist=true")).StatusCode);
        var removed = await SameAsSearchAsync(client, movie.Id, rows);
        Assert.DoesNotContain(removed.Rows, r => r.Versions.Single().Rejections.Any(x => x.Reason.Contains("already active", StringComparison.Ordinal)));
        Assert.Contains(Of(removed, rows, remux).Versions.Single().Rejections, x => x.Reason.Contains("blocklisted", StringComparison.Ordinal));

        // Imported: what was an upgrade no longer is, and the row says its file is on disk.
        var sparks = rows.Single(r => r.Title.EndsWith("1999.1080p.BluRay.x264-SPARKS", StringComparison.Ordinal)).Title;
        var webdl = rows.Single(r => r.Title.Contains("1080p.WEB-DL", StringComparison.Ordinal)).Title;
        Assert.True(Of(removed, rows, webdl).Versions.Single().Approved);
        var done = await GrabAndCompleteAsync(client, rows.Single(r => r.Title == sparks), version.Id);
        await WaitForFileAsync(client, movie.Id, version.Id);
        await WaitOffQueueAsync(client, done.GrabId!.Value);
        var imported = await SameAsSearchAsync(client, movie.Id, rows);
        Assert.Equal(ReleasePickKind.OnDisk, Assert.Single(Of(imported, rows, sparks).Picks).Kind);
        Assert.False(Of(imported, rows, webdl).Versions.Single().Approved);

        // A one-shot version added since has its own verdict and is suggested for what it accepts.
        var cut = await AddVersionAsync(client, movie.Id, new AddVersionRequest("cut", VersionMode.OneShot, hd, Constraints: new ConstraintsDto("director'?s cut", null, null, null)));
        var oneShot = Of(await SameAsSearchAsync(client, movie.Id, rows), rows, rows.Single(r => r.Title.Contains("Directors.Cut", StringComparison.Ordinal)).Title);
        Assert.True(oneShot.Versions.Single(v => v.VersionId == cut.Id).Approved);
        Assert.Equal(cut.Id, oneShot.SuggestedVersionId);
    }

    [Fact]
    public async Task Rows_of_an_indexer_switched_off_or_deleted_since_are_still_judged()
    {
        using var app = new JudgeFactory(_indexer);
        var client = await ClientAsync(app);
        var (hd, _) = await ProfilesAsync(client);
        var movie = await AddMovieAsync(client, 603, hd, (await AddRootAsync(client, _root)).Id);
        var indexer = await AddMockIndexerAsync(client, "Judge idx");
        var rows = (await SearchAsync(client, movie.Id)).Releases;
        var before = await JudgeAsync(client, movie.Id, rows);

        var off = await client.PutAsJsonAsync($"/api/v1/indexers/{indexer.Id}", new IndexerRequest(indexer.Name, IndexerImplementation.Mock, EnableInteractiveSearch: false, MinimumSeeders: 1), Json);
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        Assert.Equal(Text(before), Text(await JudgeAsync(client, movie.Id, rows)));

        Assert.True((await client.DeleteAsync($"/api/v1/indexers/{indexer.Id}")).IsSuccessStatusCode);
        var deleted = await JudgeAsync(client, movie.Id, rows);
        Assert.Equal(rows.Count, deleted.Rows.Count);
        var noSeed = rows.Single(r => r.Title.EndsWith("-NOSEED", StringComparison.Ordinal)).Title;
        Assert.False(Of(before, rows, noSeed).Versions.Single().Approved);
        Assert.True(Of(deleted, rows, noSeed).Versions.Single().Approved); // its minimum seeders went with it
    }

    [Fact]
    public async Task A_shadow_pick_shows_on_its_row()
    {
        using var app = new JudgeFactory(_indexer, new Dictionary<string, string> { ["Bigarr:Shadow:Enabled"] = "true" });
        var client = await ClientAsync(app);
        var (hd, _) = await ProfilesAsync(client);
        var movie = await AddMovieAsync(client, 603, hd, (await AddRootAsync(client, _root)).Id);
        await AddMockIndexerAsync(client, "Judge idx");
        var rows = (await SearchAsync(client, movie.Id)).Releases;

        var sent = await client.PostAsJsonAsync("/api/v1/grab", new Features.Downloads.GrabRequest(
            movie.Versions.Single().Id, rows[0].IndexerId, rows[0].Guid, rows[0].Title, rows[0].DownloadUrl, rows[0].MagnetUrl, rows[0].InfoHash,
            rows[0].Size, rows[0].Seeders, rows[0].Flags, rows[0].Protocol, rows[0].Indexer), Json);
        Assert.True(sent.IsSuccessStatusCode);

        var judged = await SameAsSearchAsync(client, movie.Id, rows);
        Assert.Equal(ReleasePickKind.Shadow, Assert.Single(Of(judged, rows, rows[0].Title).Picks).Kind);
    }

    [Fact]
    public async Task Judging_needs_the_admin_a_known_film_and_a_bounded_list_of_rows()
    {
        using var app = new JudgeFactory(_indexer);
        var row = new SearchJudgeRow("g", 1, "The.Matrix.1999.1080p.BluRay.x264-GRP", 1, 1, DateTimeOffset.UnixEpoch, IndexerFlags.None, null, default, null, null);
        async Task<HttpStatusCode> SendAsync(HttpClient client, List<SearchJudgeRow>? rows) =>
            (await client.PostAsJsonAsync("/api/v1/search/judge", new SearchJudgeRequest(999999, rows), Json)).StatusCode;

        Assert.Equal(HttpStatusCode.Unauthorized, await SendAsync(app.CreateAnonymousClient(), [row]));
        var client = await ClientAsync(app);
        Assert.Equal(HttpStatusCode.NotFound, await SendAsync(client, [row]));
        Assert.Equal(HttpStatusCode.BadRequest, await SendAsync(client, null));
        Assert.Equal(HttpStatusCode.BadRequest, await SendAsync(client, [row with { Title = null! }]));
        Assert.Equal(HttpStatusCode.BadRequest, await SendAsync(client, Enumerable.Repeat(row, SearchEndpoints.MaxJudgedRows + 1).ToList()));
    }

    /// <summary>Judges the rows, checks that no indexer was asked, then that a new search gives the same verdicts in the same order.</summary>
    private async Task<SearchJudgeResponse> SameAsSearchAsync(HttpClient client, int movieId, List<ReleaseResponse> rows)
    {
        var judged = await JudgeAsync(client, movieId, rows);
        var fresh = (await SearchAsync(client, movieId)).Releases;
        Assert.Equal(fresh.Select(r => r.Guid), judged.Rows.Select(r => rows[r.Row].Guid));
        Assert.Equal(
            Text(fresh.Select(r => new { r.CustomFormats, r.MatchesMovie, r.Rejections, r.Versions, r.SuggestedVersionId, r.Picks })),
            Text(judged.Rows.Select(r => new { r.CustomFormats, r.MatchesMovie, r.Rejections, r.Versions, r.SuggestedVersionId, r.Picks })));
        return judged;
    }

    private async Task<SearchJudgeResponse> JudgeAsync(HttpClient client, int movieId, List<ReleaseResponse> rows)
    {
        var calls = _indexer.Calls;
        var response = await client.PostAsJsonAsync("/api/v1/search/judge", new SearchJudgeRequest(movieId, rows
            .Select(r => new SearchJudgeRow(r.Guid, r.IndexerId, r.Title, r.Size, r.Seeders, r.PublishDate, r.Flags, r.InfoHash, r.Protocol, r.TmdbId, r.ImdbId)).ToList()), Json);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(calls, _indexer.Calls);
        return (await response.Content.ReadFromJsonAsync<SearchJudgeResponse>(Json))!;
    }

    private static JudgedRowResponse Of(SearchJudgeResponse judged, List<ReleaseResponse> rows, string title) => judged.Rows.Single(r => rows[r.Row].Title == title);

    private static string Text<T>(T value) => JsonSerializer.Serialize(value, Json);

    /// <summary>The mock indexer, counting what it is asked, with three releases only their ids can place.</summary>
    private sealed class CountingIndexer : IIndexerClient
    {
        public const string ByTmdb = "Matrice.1999.1080p.BluRay.x264-TMDB";
        public const string ByImdb = "Matrice.1999.1080p.BluRay.x264-IMDB";
        public const string OtherFilm = "The.Matrix.1999.1080p.BluRay.x264-OTHER";

        private readonly MockIndexerClient _mock = new(TimeProvider.System);
        private int _calls;

        public int Calls => _calls;

        public IndexerImplementation Implementation => IndexerImplementation.Mock;

        public async Task<IReadOnlyList<ReleaseInfo>> SearchAsync(Indexer indexer, MovieSearchCriteria criteria, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            return
            [
                .. await _mock.SearchAsync(indexer, criteria, cancellationToken),
                Release(indexer, ByTmdb, 31, criteria.TmdbId, null),
                Release(indexer, ByImdb, 32, null, criteria.ImdbId),
                Release(indexer, OtherFilm, 33, 27205, null),
            ];
        }

        public Task<IndexerCapabilities> GetCapabilitiesAsync(Indexer indexer, CancellationToken cancellationToken) => Counted(_mock.GetCapabilitiesAsync(indexer, cancellationToken));

        public Task<IReadOnlyList<ReleaseInfo>> FetchRecentAsync(Indexer indexer, CancellationToken cancellationToken) => Counted(_mock.FetchRecentAsync(indexer, cancellationToken));

        public Task<IReadOnlyList<ReleaseInfo>> SearchSeriesAsync(Indexer indexer, SeriesSearchCriteria criteria, Func<CancellationToken, Task> pace, CancellationToken cancellationToken) =>
            Counted(_mock.SearchSeriesAsync(indexer, criteria, pace, cancellationToken));

        public Task<IReadOnlyList<ReleaseInfo>> FetchRecentSeriesAsync(Indexer indexer, CancellationToken cancellationToken) => Counted(_mock.FetchRecentSeriesAsync(indexer, cancellationToken));

        private Task<T> Counted<T>(Task<T> answer)
        {
            Interlocked.Increment(ref _calls);
            return answer;
        }

        private static ReleaseInfo Release(Indexer indexer, string title, int seeders, int? tmdbId, string? imdbId) => new()
        {
            Guid = $"mock://{indexer.Id}/{title}",
            Title = title,
            IndexerId = indexer.Id,
            IndexerName = indexer.Name,
            IndexerPriority = indexer.Priority,
            Size = 11L * 1024 * 1024 * 1024,
            Seeders = seeders,
            PublishDate = DateTimeOffset.UnixEpoch,
            TmdbId = tmdbId,
            ImdbId = imdbId,
        };
    }

    private sealed class JudgeFactory(CountingIndexer indexer, IReadOnlyDictionary<string, string>? settings = null) : BigarrApiFactory(null, settings)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services =>
            {
                services.Remove(services.Single(s => s.ImplementationType == typeof(MockIndexerClient)));
                services.AddSingleton<IIndexerClient>(indexer);
            });
        }
    }
}
