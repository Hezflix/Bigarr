using System.Net;
using System.Text;
using Bigarr.Api.Infrastructure.Downloads.QBittorrent;
using Bigarr.Api.Infrastructure.Downloads.Torrents;
using Bigarr.Api.Tests.Indexers;
using Bigarr.Domain.Downloads;
using Microsoft.Extensions.Logging.Abstractions;

namespace Bigarr.Api.Tests.Downloads;

/// <summary>The WebUI API v2 conversation, against a scripted qBittorrent.</summary>
public sealed class QBittorrentClientTests
{
    private const string Hash = "0123456789abcdef0123456789abcdef01234567";

    private static DownloadClient Client(string? username = "admin") => new()
    {
        Name = "qbt",
        Host = "qbt.local",
        Port = 8080,
        UrlBase = "/qbittorrent",
        Username = username,
        Password = username is null ? null : "adminadmin",
        Category = "bigarr-movies",
    };

    [Fact]
    public async Task Test_logs_in_reads_the_version_and_creates_the_category()
    {
        var categoryCreated = false;
        var handler = new StubHttpHandler(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/api/v2/auth/login", StringComparison.Ordinal))
            {
                var form = request.Content!.ReadAsStringAsync().Result;
                Assert.Contains("username=admin", form);
                Assert.Contains("password=adminadmin", form);
                var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("Ok.") };
                response.Headers.TryAddWithoutValidation("Set-Cookie", "SID=abc123; HttpOnly; path=/");
                return response;
            }

            Assert.Equal("SID=abc123", request.Headers.GetValues("Cookie").Single());
            Assert.StartsWith("http://qbt.local:8080/qbittorrent", request.RequestUri.ToString());
            return path switch
            {
                "/qbittorrent/api/v2/app/version" => Text("v5.0.4"),
                "/qbittorrent/api/v2/app/webapiVersion" => Text("2.11.3"),
                "/qbittorrent/api/v2/torrents/categories" => Json(categoryCreated ? """{"bigarr-movies":{"name":"bigarr-movies","savePath":""}}""" : "{}"),
                "/qbittorrent/api/v2/torrents/createCategory" => Create(),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound),
            };

            HttpResponseMessage Create()
            {
                categoryCreated = true;
                return Text(string.Empty);
            }
        });

        var client = NewClient(handler);
        var info = await client.TestAsync(Client(), CancellationToken.None);

        Assert.Equal("v5.0.4", info.Version);
        Assert.Equal("2.11.3", info.ApiVersion);
        Assert.Equal("bigarr-movies", info.Category);
        Assert.True(info.CategoryCreated);
        Assert.Single(handler.Requests, r => r.AbsolutePath.EndsWith("/auth/login", StringComparison.Ordinal)); // one session for the whole test

        // A second call on the same configured client reuses the session.
        await client.TestAsync(Client(), CancellationToken.None);
        Assert.Single(handler.Requests, r => r.AbsolutePath.EndsWith("/auth/login", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Wrong_credentials_and_bans_are_authentication_failures()
    {
        var refused = NewClient(new StubHttpHandler(_ => Text("Fails.")));
        var ex = await Assert.ThrowsAsync<DownloadClientException>(() => refused.TestAsync(Client(), CancellationToken.None));
        Assert.Equal(DownloadClientFailureKind.Authentication, ex.Kind);
        Assert.Contains("username or the password", ex.Message);

        var banned = NewClient(new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.Forbidden)));
        ex = await Assert.ThrowsAsync<DownloadClientException>(() => banned.TestAsync(Client(), CancellationToken.None));
        Assert.Equal(DownloadClientFailureKind.Authentication, ex.Kind);
        Assert.Contains("banned", ex.Message);

        var proxied = NewClient(new StubHttpHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.Found);
            response.Headers.Location = new Uri("https://sso.example.com/login");
            return response;
        }));
        ex = await Assert.ThrowsAsync<DownloadClientException>(() => proxied.TestAsync(Client(username: null), CancellationToken.None));
        Assert.Equal(DownloadClientFailureKind.Authentication, ex.Kind);
        Assert.Contains("sso.example.com", ex.Message);

        var wrongPath = NewClient(new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)));
        ex = await Assert.ThrowsAsync<DownloadClientException>(() => wrongPath.TestAsync(Client(username: null), CancellationToken.None));
        Assert.Equal(DownloadClientFailureKind.Request, ex.Kind);
        Assert.Contains("URL base", ex.Message);
    }

    [Fact]
    public async Task An_expired_session_is_renewed_once()
    {
        var logins = 0;
        var handler = new StubHttpHandler(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/auth/login", StringComparison.Ordinal))
            {
                logins++;
                var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("Ok.") };
                response.Headers.TryAddWithoutValidation("Set-Cookie", $"SID=session{logins}; path=/");
                return response;
            }

            var sid = request.Headers.GetValues("Cookie").Single();
            return sid == "SID=session1" ? new HttpResponseMessage(HttpStatusCode.Forbidden) : Json("[]");
        });

        var items = await NewClient(handler).GetItemsAsync(Client(), CancellationToken.None);
        Assert.Empty(items);
        Assert.Equal(2, logins);
    }

    [Fact]
    public async Task Adding_a_magnet_posts_the_category_and_returns_the_hash()
    {
        string? addForm = null;
        var handler = new StubHttpHandler(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/torrents/categories", StringComparison.Ordinal))
            {
                return Json("""{"bigarr-movies":{"name":"bigarr-movies","savePath":""}}""");
            }

            if (path.EndsWith("/torrents/add", StringComparison.Ordinal))
            {
                addForm = request.Content!.ReadAsStringAsync().Result;
                return Text("Ok.");
            }

            if (path.EndsWith("/torrents/info", StringComparison.Ordinal))
            {
                Assert.Contains($"hashes={Hash}", request.RequestUri.Query);
                return Json($$"""[{"hash":"{{Hash}}","name":"The.Matrix","state":"metaDL","progress":0,"size":0,"total_size":0,"category":"bigarr-movies"}]""");
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var client = NewClient(handler);
        var request = new DownloadRequest("The.Matrix.1999.1080p.BluRay.x264-GRP", null, $"magnet:?xt=urn:btih:{Hash.ToUpperInvariant()}&dn=The.Matrix", null, 12_000_000_000, SeedRatio: 1.5, SeedTime: TimeSpan.FromHours(48));
        var id = await client.AddAsync(Client(username: null), request, CancellationToken.None);

        Assert.Equal(Hash, id);
        Assert.NotNull(addForm);
        Assert.Contains("name=urls", addForm);
        Assert.Contains("urn:btih:" + Hash.ToUpperInvariant(), addForm);
        Assert.Contains("name=category", addForm);
        Assert.Contains("bigarr-movies", addForm);
        Assert.Contains("name=ratioLimit", addForm);
        Assert.Contains("1.5", addForm);
        Assert.Contains("name=seedingTimeLimit", addForm);
        Assert.Contains("2880", addForm);
        Assert.DoesNotContain(handler.Requests, r => r.AbsolutePath.EndsWith("/auth/login", StringComparison.Ordinal)); // no credentials, no login
    }

    [Fact]
    public async Task Adding_a_torrent_link_downloads_the_file_first_and_uses_its_hash()
    {
        var torrent = BencodeTests.Torrent();
        var expected = Bencode.TryGetInfoHash(torrent)!;
        string? addForm = null;
        var handler = new StubHttpHandler(request =>
        {
            var url = request.RequestUri!.ToString();
            if (url.StartsWith("https://tracker.invalid/", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(torrent) { Headers = { ContentType = new("application/x-bittorrent") } } };
            }

            var path = request.RequestUri.AbsolutePath;
            if (path.EndsWith("/torrents/categories", StringComparison.Ordinal))
            {
                return Json("""{"bigarr-movies":{"name":"bigarr-movies"}}""");
            }

            if (path.EndsWith("/torrents/add", StringComparison.Ordinal))
            {
                addForm = request.Content!.ReadAsStringAsync().Result;
                return Text("Ok.");
            }

            if (path.EndsWith("/torrents/info", StringComparison.Ordinal))
            {
                return Json($$"""[{"hash":"{{expected}}","name":"x","state":"downloading","progress":0.1,"size":1,"total_size":1,"category":"bigarr-movies"}]""");
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var client = NewClient(handler);
        // The indexer's own hash is wrong on purpose: the file decides.
        var request = new DownloadRequest("The.Matrix.1999.1080p.BluRay.x264-GRP", "https://tracker.invalid/download/42.torrent", null, "ffffffffffffffffffffffffffffffffffffffff", 12_000_000_000);
        var id = await client.AddAsync(Client(username: null), request, CancellationToken.None);

        Assert.Equal(expected, id);
        Assert.Contains("name=torrents", addForm);
        Assert.Contains($"filename={expected}.torrent", addForm);
    }

    [Fact]
    public async Task A_login_page_instead_of_a_torrent_file_is_an_invalid_release()
    {
        var handler = new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>login</html>", Encoding.UTF8, "text/html") });
        var client = NewClient(handler);
        var request = new DownloadRequest("x", "https://tracker.invalid/download/42.torrent", null, null, 1);

        var ex = await Assert.ThrowsAsync<DownloadClientException>(() => client.AddAsync(Client(username: null), request, CancellationToken.None));
        Assert.Equal(DownloadClientFailureKind.InvalidRelease, ex.Kind);
        Assert.Contains("text/html", ex.Message);
    }

    [Fact]
    public async Task An_add_already_sent_is_waited_for_when_the_caller_goes_away()
    {
        // qBittorrent adds the torrent anyway: the caller must learn its id to record the grab.
        using var caller = new CancellationTokenSource();
        var client = NewClient(new SlowAddHandler(caller, TimeSpan.FromMilliseconds(300)), TimeProvider.System);

        Assert.Equal(Hash, await client.AddAsync(Client(username: null), Magnet, caller.Token));
        Assert.True(caller.IsCancellationRequested);
    }

    [Fact]
    public async Task A_client_that_never_answers_an_add_does_not_hold_a_caller_that_goes_away()
    {
        using var caller = new CancellationTokenSource();
        var client = NewClient(new SlowAddHandler(caller, Timeout.InfiniteTimeSpan), new HastyTime());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.AddAsync(Client(username: null), Magnet, caller.Token).WaitAsync(TimeSpan.FromSeconds(20)));
    }

    private static DownloadRequest Magnet => new("Film.2020.1080p.WEB-DL-GRP", null, $"magnet:?xt=urn:btih:{Hash}", null, 1000);

    /// <summary>The caller gives up while the add is on its way; qBittorrent answers after <paramref name="answer"/>.</summary>
    private sealed class SlowAddHandler(CancellationTokenSource caller, TimeSpan answer) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/torrents/add", StringComparison.Ordinal))
            {
                await caller.CancelAsync();
                await Task.Delay(answer, cancellationToken);
                return Text("Ok.");
            }

            return Json(path.EndsWith("/categories", StringComparison.Ordinal) ? """{"bigarr-movies":{"name":"bigarr-movies","savePath":""}}""" : $$"""[{"hash":"{{Hash}}","name":"x","state":"downloading"}]""");
        }
    }

    /// <summary>A clock whose timers go a hundred times faster, for the grace given to an add.</summary>
    private sealed class HastyTime : TimeProvider
    {
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) => new HastyTimer(System.CreateTimer(callback, state, Hasten(dueTime), period));

        private static TimeSpan Hasten(TimeSpan due) => due == Timeout.InfiniteTimeSpan ? due : due / 100;

        private sealed class HastyTimer(ITimer timer) : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => timer.Change(Hasten(dueTime), period);

            public void Dispose() => timer.Dispose();

            public ValueTask DisposeAsync() => timer.DisposeAsync();
        }
    }

    [Fact]
    public async Task Torrents_of_the_category_are_mapped_to_queue_items()
    {
        var handler = new StubHttpHandler(request =>
        {
            if (request.RequestUri!.Query.Contains("category=bigarr-tv", StringComparison.Ordinal))
            {
                // The series category is listed too, and tells its torrents apart.
                return Json($$"""[{"hash":"eeee","name":"Show.S01.1080p.WEB-DL-GRP","state":"uploading","progress":1,"size":10,"total_size":10,"amount_left":0,"eta":8640000,"category":"bigarr-tv"}]""");
            }

            Assert.Contains("category=bigarr-movies", request.RequestUri!.Query);
            return Json($$"""
                [
                  {"hash":"{{Hash}}","name":"The.Matrix.1999.1080p.BluRay.x264-GRP","state":"downloading","progress":0.25,"size":4000,"total_size":4000,"amount_left":3000,"dlspeed":1000,"eta":3,"category":"bigarr-movies","content_path":"/data/downloads/bigarr-movies/The.Matrix","added_on":1700000000,"completion_on":0,"ratio":0.1,"seeding_time":0,"num_seeds":7},
                  {"hash":"aaaa","name":"done","state":"stalledUP","progress":1,"size":10,"total_size":10,"amount_left":0,"dlspeed":0,"eta":8640000,"category":"bigarr-movies","completion_on":1700000500,"ratio":2.5,"seeding_time":3600},
                  {"hash":"bbbb","name":"broken","state":"missingFiles","progress":0.5,"size":10,"total_size":10,"amount_left":5,"eta":8640000,"category":"bigarr-movies"},
                  {"hash":"cccc","name":"stalled","state":"stalledDL","progress":0.5,"size":10,"total_size":10,"amount_left":5,"eta":8640000,"category":"bigarr-movies"},
                  {"hash":"dddd","name":"paused","state":"stoppedDL","progress":0.5,"size":10,"total_size":10,"amount_left":5,"eta":8640000,"category":"bigarr-movies"},
                  {"hash":"ffff","name":"moving","state":"moving","progress":1,"size":10,"total_size":10,"amount_left":0,"eta":8640000,"category":"bigarr-movies"},
                  {"hash":"gggg","name":"rechecking","state":"checkingUP","progress":1,"size":10,"total_size":10,"amount_left":0,"eta":8640000,"category":"bigarr-movies"}
                ]
                """);
        });

        var items = await NewClient(handler).GetItemsAsync(Client(username: null), CancellationToken.None);

        Assert.Equal(8, items.Count);
        Assert.Equal("bigarr-tv", items[7].Category);
        Assert.Equal("bigarr-movies", items[0].Category);
        var downloading = items[0];
        Assert.Equal(Hash, downloading.DownloadId);
        Assert.Equal(DownloadItemStatus.Downloading, downloading.Status);
        Assert.Equal(0.25, downloading.Progress);
        Assert.Equal(3000, downloading.RemainingSize);
        Assert.Equal(TimeSpan.FromSeconds(3), downloading.Eta);
        Assert.Equal("/data/downloads/bigarr-movies/The.Matrix", downloading.OutputPath);
        Assert.Equal(7, downloading.Seeders);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1700000000), downloading.AddedAt);
        Assert.Null(downloading.CompletedAt);

        var done = items[1];
        Assert.Equal(DownloadItemStatus.Completed, done.Status);
        Assert.Null(done.Eta);
        Assert.Equal(2.5, done.Ratio);
        Assert.Equal(TimeSpan.FromHours(1), done.SeedingTime);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1700000500), done.CompletedAt);

        Assert.Equal(DownloadItemStatus.Errored, items[2].Status);
        Assert.Contains("cannot find the files", items[2].Message);
        Assert.Equal(DownloadItemStatus.Stalled, items[3].Status);
        Assert.Equal(DownloadItemStatus.Paused, items[4].Status);

        // Files being moved or rechecked are not ready to import: neither counts as completed, and the queue shows why.
        Assert.Equal(DownloadItemStatus.Downloading, items[5].Status);
        Assert.Equal("qBittorrent is moving the files.", items[5].Message);
        Assert.Equal(DownloadItemStatus.Queued, items[6].Status);
        Assert.Equal("Checking files.", items[6].Message);
    }

    [Theory]
    [InlineData("error", DownloadItemStatus.Errored)]
    [InlineData("missingFiles", DownloadItemStatus.Errored)]
    [InlineData("pausedDL", DownloadItemStatus.Paused)]
    [InlineData("queuedDL", DownloadItemStatus.Queued)]
    [InlineData("metaDL", DownloadItemStatus.Queued)]
    [InlineData("forcedDL", DownloadItemStatus.Downloading)]
    [InlineData("uploading", DownloadItemStatus.Completed)]
    [InlineData("pausedUP", DownloadItemStatus.Completed)]
    [InlineData("stalledUP", DownloadItemStatus.Completed)]
    [InlineData("moving", DownloadItemStatus.Downloading)]
    [InlineData("checkingUP", DownloadItemStatus.Queued)]
    [InlineData("whatever", DownloadItemStatus.Unknown)]
    public void Every_qbittorrent_state_has_a_status(string state, DownloadItemStatus expected) => Assert.Equal(expected, QBittorrentClient.StatusOf(state));

    private static QBittorrentClient NewClient(HttpMessageHandler handler) => NewClient(handler, TimeProvider.System);

    private static QBittorrentClient NewClient(HttpMessageHandler handler, TimeProvider time)
    {
        var factory = new StubHttpClientFactory(handler);
        return new QBittorrentClient(factory, new TorrentFileFetcher(factory), time, NullLogger<QBittorrentClient>.Instance);
    }

    private static HttpResponseMessage Text(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "text/plain") };

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
}
