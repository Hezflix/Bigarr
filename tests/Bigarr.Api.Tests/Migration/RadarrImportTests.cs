using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Bigarr.Api.Features.Library;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Api.Tests.Auth;
using Bigarr.Api.Tests.Compat;
using Bigarr.Api.Tests.Hosting;
using Bigarr.Domain.Acquisition;
using Bigarr.Domain.History;
using Bigarr.Domain.Indexers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Bigarr.Api.Tests.Migration;

/// <summary>
/// Moving in from Radarr: a standard Radarr becomes <c>1080p</c> versions with their files, flags, tags and
/// exclusions, history, blocklist, custom formats and profile scores; a 4K Radarr imported afterwards adds <c>4k</c> versions to the same films; a second pass updates instead
/// of duplicating. Radarr is played by a fake HTTP server; the library folder is a temp directory.
/// </summary>
public sealed class RadarrImportTests(BigarrApiFactory factory) : IClassFixture<BigarrApiFactory>
{
    private const string Key = "radarr-secret";
    private const int PulpFiction = 680;
    private const int ForrestGump = 13;
    private const int Heat = 949;
    private const int FightClub = 550;

    [Fact]
    public async Task A_radarr_library_becomes_versions_and_a_4k_radarr_adds_second_versions_to_the_same_films()
    {
        var session = await CompatTestHelpers.SessionAsync(factory);
        var (hd, uhd, _) = await CompatTestHelpers.SetupAsync(session);
        var hdRoot = await AddRootAsync(session, Directory.CreateTempSubdirectory("bigarr-import-hd-").FullName);
        var uhdRoot = await AddRootAsync(session, Directory.CreateTempSubdirectory("bigarr-import-4k-").FullName);

        // Radarr's /radarr-movies is Bigarr's hdRoot: only Pulp Fiction's file is really there.
        var pulpFolder = Directory.CreateDirectory(Path.Combine(hdRoot.Path, "Pulp Fiction (1994)")).FullName;
        await File.WriteAllBytesAsync(Path.Combine(pulpFolder, "Pulp.Fiction.1994.1080p.BluRay.x264-GRP.mkv"), new byte[2048]);

        // An indexer Radarr names, synced here under the same name: imported blocklist entries link to it.
        int oldSchoolId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BigarrDbContext>();
            var indexer = new Indexer { Name = "The Old School (Prowlarr)", Implementation = IndexerImplementation.Mock, EnableRss = false, EnableAutomaticSearch = false, EnableInteractiveSearch = false };
            db.Indexers.Add(indexer);
            await db.SaveChangesAsync();
            oldSchoolId = indexer.Id;
        }

        await using var radarr = await FakeHttpServer.StartAsync();
        radarr.Responder = r => Answer(r, "/radarr-movies", StandardMovies(heatMonitored: false));

        // Preview: what the mapping screen shows.
        var previewResponse = await session.PostAsJsonAsync("/api/v1/migration/radarr/preview", new { url = radarr.Url, apiKey = Key });
        Assert.Equal(HttpStatusCode.OK, previewResponse.StatusCode);
        var preview = await previewResponse.ReadJsonAsync();
        Assert.Equal("1080p", preview.GetProperty("suggestedVersionName").GetString());
        Assert.Equal(3, preview.GetProperty("movies").GetInt32());
        Assert.Equal(2, preview.GetProperty("withFile").GetInt32());
        Assert.Equal(0, preview.GetProperty("alreadyInLibrary").GetInt32());
        Assert.Equal(1, preview.GetProperty("exclusions").GetInt32());
        Assert.Equal(History().Length, preview.GetProperty("historyRecords").GetInt32());
        Assert.Equal(Blocklist().Length, preview.GetProperty("blocklist").GetInt32());
        Assert.Equal(2, preview.GetProperty("customFormats").GetInt32());
        var profiles = preview.GetProperty("profiles").EnumerateArray().ToDictionary(p => p.GetProperty("name").GetString()!, p => p);
        Assert.Equal(hd, profiles["HD-1080p"].GetProperty("suggestedProfileId").GetInt32());
        Assert.Equal(uhd, profiles["Ultra-HD"].GetProperty("suggestedProfileId").GetInt32());
        var root = preview.GetProperty("rootFolders").EnumerateArray().Single();
        Assert.Equal("/radarr-movies", root.GetProperty("path").GetString());
        Assert.False(root.GetProperty("reachable").GetBoolean());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("suggestedRootFolderId").ValueKind);
        Assert.Equal("seerr", preview.GetProperty("tags").EnumerateArray().Single().GetProperty("label").GetString());

        var refused = await session.PostAsJsonAsync("/api/v1/migration/radarr/preview", new { url = radarr.Url, apiKey = "nope" });
        Assert.Equal(HttpStatusCode.BadGateway, refused.StatusCode);

        // The standard Radarr lands as 1080p versions.
        var status = await ImportAsync(session, radarr.Url, "1080p", new Dictionary<string, int> { ["1"] = hd, ["2"] = uhd }, new Dictionary<string, int> { ["/radarr-movies"] = hdRoot.Id });
        Assert.Equal("completed", status.GetProperty("state").GetString());
        Assert.Equal(3, status.GetProperty("moviesAdded").GetInt32());
        Assert.Equal(3, status.GetProperty("versionsAdded").GetInt32());
        Assert.Equal(1, status.GetProperty("filesAdded").GetInt32());
        Assert.Equal(1, status.GetProperty("filesMissing").GetInt32());
        Assert.Equal(1, status.GetProperty("tagsAdded").GetInt32());
        Assert.Equal(1, status.GetProperty("exclusionsAdded").GetInt32());
        Assert.Equal(5, status.GetProperty("historyAdded").GetInt32());
        Assert.Equal(3, status.GetProperty("blocklistAdded").GetInt32());
        Assert.Equal(2, status.GetProperty("customFormatsAdded").GetInt32());
        Assert.Equal(0, status.GetProperty("customFormatsUpdated").GetInt32());
        Assert.Equal(2, status.GetProperty("profilesScored").GetInt32());
        Assert.Equal(0, status.GetProperty("failed").GetInt32());
        Assert.Equal(0, status.GetProperty("skipped").GetInt32());
        var gumpIssue = status.GetProperty("issues").EnumerateArray().Single(i => i.GetProperty("tmdbId").GetInt32() == ForrestGump);
        Assert.StartsWith("File not found", gumpIssue.GetProperty("reason").GetString(), StringComparison.Ordinal);
        Assert.Equal(JsonValueKind.Number, gumpIssue.GetProperty("movieId").ValueKind);

        var movies = await MoviesAsync(session);
        var pulp = movies[PulpFiction];
        var pulpVersion = pulp.GetProperty("versions").EnumerateArray().Single();
        Assert.Equal("1080p", pulpVersion.GetProperty("name").GetString());
        Assert.True(pulpVersion.GetProperty("monitored").GetBoolean());
        Assert.True(pulpVersion.GetProperty("isDefault").GetBoolean());
        Assert.Equal("Pulp Fiction (1994)", pulpVersion.GetProperty("folderName").GetString());
        Assert.Equal("Bluray-1080p", pulpVersion.GetProperty("file").GetProperty("quality").GetString());
        Assert.Equal(2048, pulpVersion.GetProperty("file").GetProperty("size").GetInt64());
        Assert.Equal("GRP", pulpVersion.GetProperty("file").GetProperty("releaseGroup").GetString());
        Assert.Single(pulpVersion.GetProperty("tags").EnumerateArray());
        Assert.Equal("Pulp Fiction", pulp.GetProperty("title").GetString());
        Assert.Equal(1994, pulp.GetProperty("year").GetInt32());
        Assert.Equal("en", pulp.GetProperty("originalLanguage").GetString());

        Assert.Equal(JsonValueKind.Null, movies[ForrestGump].GetProperty("versions").EnumerateArray().Single().GetProperty("file").ValueKind);
        var heat = movies[Heat].GetProperty("versions").EnumerateArray().Single();
        Assert.False(heat.GetProperty("monitored").GetBoolean());
        Assert.Equal("announced", heat.GetProperty("minimumAvailability").GetString());

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BigarrDbContext>();
            Assert.True(await db.MovieExclusions.AnyAsync(e => e.TmdbId == FightClub));
            Assert.True(await db.Tags.AnyAsync(t => t.Label == "seerr"));

            // Radarr's history of Pulp Fiction, in order: the second import follows an upgrade deletion, so it is an upgrade.
            var pulpHistory = await db.History.Where(h => h.TmdbId == PulpFiction).OrderBy(h => h.CreatedAt).ToListAsync();
            Assert.Equal([HistoryEventType.Grabbed, HistoryEventType.Imported, HistoryEventType.FileDeleted, HistoryEventType.Upgraded], pulpHistory.Select(h => h.EventType));
            Assert.All(pulpHistory, h => Assert.Equal("1080p", h.VersionName));
            Assert.All(pulpHistory, h => Assert.Equal("radarr", h.Data["importedFrom"]));
            var grabbed = pulpHistory[0];
            Assert.Equal("Pulp.Fiction.1994.720p.BluRay.x264-OLD", grabbed.SourceTitle);
            Assert.Equal("The Old School (Prowlarr)", grabbed.IndexerName);
            Assert.Equal("qBittorrent", grabbed.Data["downloadClient"]);
            Assert.Equal("ABCDEF", grabbed.Data["downloadId"]);
            Assert.Equal("Bluray-720p", grabbed.Data["quality"]);
            Assert.Equal("https://tos.invalid/torrent/1", grabbed.Data["nzbInfoUrl"]);
            Assert.Equal(new DateTime(2024, 1, 2, 10, 0, 0), grabbed.CreatedAt);
            Assert.Equal("/radarr-movies/Pulp Fiction (1994)/Pulp.Fiction.1994.720p.BluRay.x264-OLD.mkv", pulpHistory[1].Data["path"]);
            Assert.Null(pulpHistory[1].MediaFileId);
            Assert.Equal("Upgrade", pulpHistory[2].Data["reason"]);
            var upgraded = pulpHistory[3];
            Assert.Equal("Bluray-720p", upgraded.Data["previousQuality"]);
            Assert.Equal("Bluray-1080p", upgraded.Data["quality"]);
            Assert.NotNull(upgraded.MediaFileId);

            // Radarr's media info is on the file until Bigarr's probe reads it.
            var pulpFile = await db.MediaFiles.AsNoTracking().SingleAsync(f => f.RelativePath == "Pulp.Fiction.1994.1080p.BluRay.x264-GRP.mkv");
            Assert.True(pulpFile.MediaInfoFromArr);
            Assert.Equal("x264", pulpFile.MediaInfo!.VideoCodec);
            Assert.Equal(1920, pulpFile.MediaInfo.Width);
            Assert.Equal(800, pulpFile.MediaInfo.Height);
            Assert.Equal("DTS-HD MA", pulpFile.MediaInfo.AudioCodec);
            Assert.Equal(7.1, pulpFile.MediaInfo.AudioChannels);
            Assert.Equal(["English"], pulpFile.MediaInfo.AudioLanguages);
            Assert.Equal(["English", "French"], pulpFile.MediaInfo.Subtitles);
            Assert.Equal(new TimeSpan(2, 34, 11), pulpFile.MediaInfo.RunTime);

            // Radarr's formats, and the scores and thresholds of each Radarr profile on the Bigarr profile it maps to.
            var x265 = await db.CustomFormats.SingleAsync(f => f.Name == "Radarr x265");
            Assert.Contains("ReleaseTitleSpecification", x265.SpecificationsJson, StringComparison.Ordinal);
            var uhdFormat = await db.CustomFormats.SingleAsync(f => f.Name == "Radarr 2160p");
            var hdProfile = await db.QualityProfiles.Include(p => p.FormatScores).SingleAsync(p => p.Id == hd);
            Assert.Equal(-10000, hdProfile.FormatScores.Single(s => s.CustomFormatId == x265.Id).Score);
            Assert.DoesNotContain(hdProfile.FormatScores, s => s.CustomFormatId == uhdFormat.Id);
            Assert.Equal(100, hdProfile.CutoffFormatScore);
            Assert.Equal(1, hdProfile.MinUpgradeFormatScore);
            var uhdProfile = await db.QualityProfiles.Include(p => p.FormatScores).SingleAsync(p => p.Id == uhd);
            Assert.Equal(500, uhdProfile.FormatScores.Single(s => s.CustomFormatId == uhdFormat.Id).Score);
            Assert.Equal(1000, uhdProfile.CutoffFormatScore);

            var gumpFailed = await db.History.SingleAsync(h => h.TmdbId == ForrestGump);
            Assert.Equal(HistoryEventType.DownloadFailed, gumpFailed.EventType);
            Assert.Equal("Stalled", gumpFailed.Data["reason"]);

            // Radarr's blocklist on the 1080p versions, title only; the same title twice is one entry, the gone film's is left out.
            var pulpBlocklist = await BlocklistOfAsync(db, PulpFiction, "1080p");
            Assert.Equal(["Pulp.Fiction.1994.1080p.WEB-DL.x264-FAKE", "Pulp.Fiction.1994.2160p.HDR.x265-BAD"], pulpBlocklist.Select(b => b.SourceTitle));
            Assert.All(pulpBlocklist, b => Assert.Null(b.ReleaseGuid));
            Assert.All(pulpBlocklist, b => Assert.Null(b.InfoHash));
            Assert.Equal(oldSchoolId, pulpBlocklist[0].IndexerId);
            Assert.Equal("The Old School (Prowlarr)", pulpBlocklist[0].IndexerName);
            Assert.Equal("Manually blocklisted", pulpBlocklist[0].Reason);
            Assert.Equal(new DateTime(2024, 1, 5, 8, 0, 0), pulpBlocklist[0].CreatedAt);
            Assert.Null(pulpBlocklist[1].IndexerId);
            Assert.Equal("Nyaa.si", pulpBlocklist[1].IndexerName);
            var gumpBlocked = Assert.Single(await BlocklistOfAsync(db, ForrestGump, "1080p"));
            Assert.Equal("Forrest.Gump.1994.1080p.WEB-DL.x264-GRP", gumpBlocked.SourceTitle);
            Assert.Null(gumpBlocked.Reason);
            Assert.Equal(3, await db.Blocklist.CountAsync());
            Assert.False(await db.History.AnyAsync(h => h.EventType == HistoryEventType.Blocklisted));
        }

        // A 4K Radarr, imported as 4k: Pulp Fiction gains a second version, the 1080p stays the default.
        var pulp4kFolder = Directory.CreateDirectory(Path.Combine(uhdRoot.Path, "Pulp Fiction (1994)")).FullName;
        await File.WriteAllBytesAsync(Path.Combine(pulp4kFolder, "Pulp.Fiction.1994.2160p.UHD.BluRay.x265-GRP.mkv"), new byte[4096]);
        await using var radarr4k = await FakeHttpServer.StartAsync();
        radarr4k.Responder = r => Answer(r, "/radarr-4k", UhdMovies());

        status = await ImportAsync(session, radarr4k.Url, "4k", new Dictionary<string, int> { ["2"] = uhd }, new Dictionary<string, int> { ["/radarr-4k"] = uhdRoot.Id });
        Assert.Equal("completed", status.GetProperty("state").GetString());
        Assert.Equal(0, status.GetProperty("moviesAdded").GetInt32());
        Assert.Equal(1, status.GetProperty("versionsAdded").GetInt32());
        Assert.Equal(1, status.GetProperty("filesAdded").GetInt32());
        Assert.Equal(0, status.GetProperty("customFormatsAdded").GetInt32());
        Assert.Equal(2, status.GetProperty("customFormatsUpdated").GetInt32());
        Assert.Equal(1, status.GetProperty("profilesScored").GetInt32());
        Assert.Equal(0, status.GetProperty("blocklistAdded").GetInt32());

        movies = await MoviesAsync(session);
        var pulpVersions = movies[PulpFiction].GetProperty("versions").EnumerateArray().ToDictionary(v => v.GetProperty("name").GetString()!, v => v);
        Assert.Equal(["1080p", "4k"], pulpVersions.Keys.Order());
        Assert.True(pulpVersions["1080p"].GetProperty("isDefault").GetBoolean());
        Assert.False(pulpVersions["4k"].GetProperty("isDefault").GetBoolean());
        Assert.Equal(uhd, pulpVersions["4k"].GetProperty("qualityProfileId").GetInt32());
        Assert.Equal("Bluray-2160p", pulpVersions["4k"].GetProperty("file").GetProperty("quality").GetString());
        Assert.Equal(uhdRoot.Id, pulpVersions["4k"].GetProperty("rootFolderId").GetInt32());

        // The standard Radarr's entries belong to its films: the 4k version gets none of them.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BigarrDbContext>();
            Assert.Empty(await BlocklistOfAsync(db, PulpFiction, "4k"));
            Assert.Equal(2, (await BlocklistOfAsync(db, PulpFiction, "1080p")).Count);
        }

        // A grab copied before the release page was kept gets it on the next run.
        await DropReleasePageAsync(factory, h => h.TmdbId == PulpFiction && h.VersionName == "1080p" && h.EventType == HistoryEventType.Grabbed);

        // The standard Radarr again, Heat monitored now: settings are updated, nothing is duplicated.
        radarr.Responder = r => Answer(r, "/radarr-movies", StandardMovies(heatMonitored: true));
        status = await ImportAsync(session, radarr.Url, "1080p", new Dictionary<string, int> { ["1"] = hd, ["2"] = uhd }, new Dictionary<string, int> { ["/radarr-movies"] = hdRoot.Id });
        Assert.Equal("completed", status.GetProperty("state").GetString());
        Assert.Equal(0, status.GetProperty("moviesAdded").GetInt32());
        Assert.Equal(0, status.GetProperty("versionsAdded").GetInt32());
        Assert.Equal(3, status.GetProperty("versionsUpdated").GetInt32());
        Assert.Equal(0, status.GetProperty("historyAdded").GetInt32());
        Assert.Equal(0, status.GetProperty("blocklistAdded").GetInt32());
        Assert.Equal("https://tos.invalid/torrent/1", await ReleasePageAsync(factory, h => h.TmdbId == PulpFiction && h.VersionName == "1080p" && h.EventType == HistoryEventType.Grabbed));

        movies = await MoviesAsync(session);
        Assert.True(movies[Heat].GetProperty("versions").EnumerateArray().Single().GetProperty("monitored").GetBoolean());
        Assert.Equal(2, movies[PulpFiction].GetProperty("versions").GetArrayLength());
    }

    [Fact]
    public async Task An_import_with_an_unknown_profile_or_root_folder_is_refused_before_it_starts()
    {
        var session = await CompatTestHelpers.SessionAsync(factory);
        var badProfile = await session.PostAsJsonAsync("/api/v1/migration/radarr/import", new { url = "http://radarr:7878", apiKey = Key, versionName = "1080p", profileMap = new Dictionary<string, int> { ["1"] = 99999 }, rootFolderMap = new Dictionary<string, int>() });
        Assert.Equal(HttpStatusCode.BadRequest, badProfile.StatusCode);

        var badName = await session.PostAsJsonAsync("/api/v1/migration/radarr/import", new { url = "http://radarr:7878", apiKey = Key, versionName = "Not A Slug", profileMap = new Dictionary<string, int>(), rootFolderMap = new Dictionary<string, int>() });
        Assert.Equal(HttpStatusCode.BadRequest, badName.StatusCode);
    }

    private static async Task<JsonElement> ImportAsync(HttpClient session, string url, string versionName, Dictionary<string, int> profileMap, Dictionary<string, int> rootFolderMap)
    {
        var started = await session.PostAsJsonAsync("/api/v1/migration/radarr/import", new { url, apiKey = Key, versionName, profileMap, rootFolderMap });
        Assert.Equal(HttpStatusCode.Accepted, started.StatusCode);

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(60);
        while (true)
        {
            var status = await (await session.GetAsync("/api/v1/migration/radarr/status")).ReadJsonAsync();
            var state = status.GetProperty("state").GetString();
            if (state is "completed" or "failed")
            {
                Assert.Equal(JsonValueKind.Null, status.GetProperty("error").ValueKind);
                return status;
            }

            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException($"The import did not finish: {status}");
            }

            await Task.Delay(150);
        }
    }

    /// <summary>The full record of every film, by TMDB id: the list only carries summaries.</summary>
    private static async Task<Dictionary<int, JsonElement>> MoviesAsync(HttpClient session)
    {
        var list = await (await session.GetAsync("/api/v1/movies")).ReadJsonAsync();
        var movies = new Dictionary<int, JsonElement>();
        foreach (var summary in list.EnumerateArray())
        {
            var tmdbId = summary.GetProperty("tmdbId").GetInt32();
            if (tmdbId is PulpFiction or ForrestGump or Heat)
            {
                movies[tmdbId] = await (await session.GetAsync($"/api/v1/movies/{summary.GetProperty("id").GetInt32()}")).ReadJsonAsync();
            }
        }

        return movies;
    }

    /// <summary>The blocklist of one version of a film, oldest first.</summary>
    private static Task<List<BlocklistEntry>> BlocklistOfAsync(BigarrDbContext db, int tmdbId, string versionName) =>
        (from entry in db.Blocklist
         join version in db.MovieVersions on entry.TargetId equals version.Id
         where version.Movie.TmdbId == tmdbId && version.Name == versionName
         orderby entry.CreatedAt
         select entry).ToListAsync();

    private static async Task<RootFolderResponse> AddRootAsync(HttpClient session, string path)
    {
        var created = await session.PostAsJsonAsync("/api/v1/rootfolders", new AddRootFolderRequest(path));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        return (await created.Content.ReadFromJsonAsync<RootFolderResponse>(CompatTestHelpers.Json))!;
    }

    /// <summary>The fake Radarr: key checked like the real one, then the six resources the import reads.</summary>
    private static FakeHttpServer.Answer? Answer(FakeHttpServer.Received request, string rootPath, object[] movies)
    {
        if (!request.Headers.TryGetValue("X-Api-Key", out var key) || key != Key)
        {
            return new FakeHttpServer.Answer(401, """{"message":"Unauthorized"}""");
        }

        return request.Path switch
        {
            "/api/v3/system/status" => Json(new { appName = "Radarr", version = "5.14.0.9383", instanceName = "Radarr" }),
            "/api/v3/qualityprofile" => Json(new object[]
            {
                new { id = 1, name = "HD-1080p", formatItems = new object[] { new { format = 1, name = "Radarr x265", score = -10000 }, new { format = 2, name = "Radarr 2160p", score = 0 } }, minFormatScore = 0, cutoffFormatScore = 100, minUpgradeFormatScore = 1 },
                new { id = 2, name = "Ultra-HD", formatItems = new object[] { new { format = 1, name = "Radarr x265", score = 0 }, new { format = 2, name = "Radarr 2160p", score = 500 } }, minFormatScore = 0, cutoffFormatScore = 1000, minUpgradeFormatScore = 10 },
            }),
            "/api/v3/customformat" => Json(new object[]
            {
                CustomFormat(1, "Radarr x265", "ReleaseTitleSpecification", "[xh][ ._-]?265|\\bHEVC(\\b|\\d)"),
                CustomFormat(2, "Radarr 2160p", "ResolutionSpecification", 2160),
            }),
            "/api/v3/rootfolder" => Json(new object[] { new { id = 1, path = rootPath } }),
            "/api/v3/tag" => Json(new object[] { new { id = 1, label = "Seerr" } }),
            "/api/v3/movie" => Json(movies),
            "/api/v3/exclusions" => Json(new object[] { new { id = 1, tmdbId = FightClub, movieTitle = "Fight Club", movieYear = 1999 } }),
            "/api/v3/history" => HistoryPage(request.Query),
            "/api/v3/blocklist" => BlocklistPage(request.Query),
            _ => null,
        };
    }

    /// <summary>A grab line as an import made before <c>nzbInfoUrl</c> was copied left it: without the release page.</summary>
    private static async Task DropReleasePageAsync(BigarrApiFactory factory, System.Linq.Expressions.Expression<Func<HistoryEvent, bool>> line)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BigarrDbContext>();
        var row = await db.History.SingleAsync(line);
        Assert.True(row.Data.ContainsKey("nzbInfoUrl"));
        row.Data = row.Data.Where(kv => kv.Key != "nzbInfoUrl").ToDictionary(kv => kv.Key, kv => kv.Value);
        await db.SaveChangesAsync();
    }

    private static async Task<string?> ReleasePageAsync(BigarrApiFactory factory, System.Linq.Expressions.Expression<Func<HistoryEvent, bool>> line)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BigarrDbContext>();
        return (await db.History.AsNoTracking().SingleAsync(line)).Data.GetValueOrDefault("nzbInfoUrl");
    }

    /// <summary>Radarr's paged history: <c>page</c> and <c>pageSize</c> from the query, records oldest first.</summary>
    private static FakeHttpServer.Answer HistoryPage(string query)
    {
        var parameters = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(query);
        var page = int.Parse(parameters["page"].ToString(), System.Globalization.CultureInfo.InvariantCulture);
        var pageSize = int.Parse(parameters["pageSize"].ToString(), System.Globalization.CultureInfo.InvariantCulture);
        var all = History();
        return Json(new { page, pageSize, totalRecords = all.Length, records = all.Skip((page - 1) * pageSize).Take(pageSize).ToArray() });
    }

    /// <summary>
    /// Pulp Fiction (Radarr id 1) grabbed in 720p, imported, then upgraded to the 1080p file on disk (file id 700); an
    /// ignored download that Bigarr has no word for; a failed Forrest Gump (id 2); a line of a film Radarr no longer has.
    /// </summary>
    private static object[] History() =>
    [
        HistoryItem(1, 1, "grabbed", "2024-01-02T10:00:00Z", "Pulp.Fiction.1994.720p.BluRay.x264-OLD", 6, "Bluray-720p", "ABCDEF",
            new() { ["indexer"] = "The Old School (Prowlarr)", ["downloadClient"] = "qBittorrent", ["downloadClientName"] = "qBittorrent", ["size"] = "4000000000", ["guid"] = "tos-1", ["protocol"] = "torrent", ["indexerFlags"] = "0", ["nzbInfoUrl"] = "https://tos.invalid/torrent/1" }),
        HistoryItem(2, 1, "downloadFolderImported", "2024-01-02T11:00:00Z", "Pulp.Fiction.1994.720p.BluRay.x264-OLD", 6, "Bluray-720p", "ABCDEF",
            new() { ["fileId"] = "650", ["droppedPath"] = "/downloads/Pulp.Fiction.1994.720p.BluRay.x264-OLD.mkv", ["importedPath"] = "/radarr-movies/Pulp Fiction (1994)/Pulp.Fiction.1994.720p.BluRay.x264-OLD.mkv", ["downloadClientName"] = "qBittorrent" }),
        HistoryItem(3, 1, "movieFileDeleted", "2024-02-02T00:00:00Z", "/radarr-movies/Pulp Fiction (1994)/Pulp.Fiction.1994.720p.BluRay.x264-OLD.mkv", 6, "Bluray-720p", null,
            new() { ["reason"] = "Upgrade", ["size"] = "4000000000" }),
        HistoryItem(4, 1, "downloadFolderImported", "2024-02-02T00:00:01Z", "Pulp.Fiction.1994.1080p.BluRay.x264-GRP", 7, "Bluray-1080p", "123456",
            new() { ["fileId"] = "700", ["droppedPath"] = "/downloads/Pulp.Fiction.1994.1080p.BluRay.x264-GRP.mkv", ["importedPath"] = "/radarr-movies/Pulp Fiction (1994)/Pulp.Fiction.1994.1080p.BluRay.x264-GRP.mkv" }),
        HistoryItem(5, 1, "downloadIgnored", "2024-03-01T00:00:00Z", "Pulp.Fiction.1994.CAM", 0, "Unknown", "ZZZ", new() { ["message"] = "Manually ignored" }),
        HistoryItem(6, 2, "downloadFailed", "2024-03-02T00:00:00Z", "Forrest.Gump.1994.1080p.WEB-DL.x264-GRP", 3, "WEBDL-1080p", "FFF", new() { ["message"] = "Stalled", ["downloadClientName"] = "qBittorrent" }),
        HistoryItem(7, 42, "grabbed", "2024-03-03T00:00:00Z", "Gone.Film.2001.1080p", 7, "Bluray-1080p", "GGG", new() { ["indexer"] = "Nyaa.si" }),
    ];

    /// <summary>Radarr's paged blocklist: <c>page</c> and <c>pageSize</c> from the query, records oldest first.</summary>
    private static FakeHttpServer.Answer BlocklistPage(string query)
    {
        var parameters = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(query);
        var page = int.Parse(parameters["page"].ToString(), System.Globalization.CultureInfo.InvariantCulture);
        var pageSize = int.Parse(parameters["pageSize"].ToString(), System.Globalization.CultureInfo.InvariantCulture);
        var all = Blocklist();
        return Json(new { page, pageSize, totalRecords = all.Length, records = all.Skip((page - 1) * pageSize).Take(pageSize).ToArray() });
    }

    /// <summary>
    /// Two Pulp Fiction (Radarr id 1) releases, the second listed again in other case; the Forrest Gump (id 2) release that
    /// failed, without a message, from an indexer Bigarr does not have; a release of a film Radarr no longer has.
    /// </summary>
    private static object[] Blocklist() =>
    [
        BlocklistItem(1, 1, "Pulp.Fiction.1994.1080p.WEB-DL.x264-FAKE", "2024-01-05T08:00:00Z", "The Old School (Prowlarr)", "Manually blocklisted"),
        BlocklistItem(2, 1, "Pulp.Fiction.1994.2160p.HDR.x265-BAD", "2024-01-06T08:00:00Z", "Nyaa.si", "Wrong resolution"),
        BlocklistItem(3, 1, "pulp.fiction.1994.2160p.hdr.x265-bad", "2024-01-07T08:00:00Z", "Nyaa.si", "Wrong resolution"),
        BlocklistItem(4, 2, "Forrest.Gump.1994.1080p.WEB-DL.x264-GRP", "2024-03-02T00:00:00Z", "Nyaa.si", " "),
        BlocklistItem(5, 42, "Gone.Film.2001.1080p", "2024-03-03T00:00:00Z", "Nyaa.si", "Stalled"),
    ];

    /// <summary>A blocklist record in Radarr's shape: no release guid, no info hash.</summary>
    private static object BlocklistItem(int id, int movieId, string sourceTitle, string date, string indexer, string message) => new
    {
        id,
        movieId,
        sourceTitle,
        languages = new object[] { new { id = 1, name = "English" } },
        quality = new { quality = new { id = 7, name = "Bluray-1080p" }, revision = new { version = 1, real = 0, isRepack = false } },
        customFormats = Array.Empty<object>(),
        date,
        protocol = "torrent",
        indexer,
        message,
    };

    private static object HistoryItem(int id, int movieId, string eventType, string date, string sourceTitle, int qualityId, string qualityName, string? downloadId, Dictionary<string, string> data) => new
    {
        id,
        movieId,
        sourceTitle,
        languages = new object[] { new { id = 1, name = "English" } },
        quality = new { quality = new { id = qualityId, name = qualityName }, revision = new { version = 1, real = 0, isRepack = false } },
        customFormats = Array.Empty<object>(),
        customFormatScore = 0,
        qualityCutoffNotMet = false,
        date,
        downloadId,
        eventType,
        data,
    };

    /// <summary>A custom format in Radarr's API shape: <c>fields</c> as an array of <c>{name, value}</c>.</summary>
    private static object CustomFormat(int id, string name, string implementation, object value) => new
    {
        id,
        name,
        includeCustomFormatWhenRenaming = false,
        specifications = new object[]
        {
            new { name, implementation, negate = false, required = true, fields = new object[] { new { order = 0, name = "value", label = "Value", value } } },
        },
    };

    private static FakeHttpServer.Answer Json(object body) => new(200, JsonSerializer.Serialize(body, new JsonSerializerOptions(JsonSerializerDefaults.Web)));

    private static object[] StandardMovies(bool heatMonitored) =>
    [
        Movie(1, "Pulp Fiction", 1994, PulpFiction, "tt0110912", "/radarr-movies", "Pulp Fiction (1994)", true, 1, [1],
            MovieFile("Pulp.Fiction.1994.1080p.BluRay.x264-GRP.mkv", 7, "Bluray-1080p", 1080, 2048,
                new { videoCodec = "x264", resolution = "1920x800", audioCodec = "DTS-HD MA", audioChannels = 7.1, audioLanguages = "eng", runTime = "2:34:11", subtitles = "eng/fre" })),
        Movie(2, "Forrest Gump", 1994, ForrestGump, "tt0109830", "/radarr-movies", "Forrest Gump (1994)", true, 1, [],
            MovieFile("Forrest.Gump.1994.1080p.WEB-DL.x264-GRP.mkv", 3, "WEBDL-1080p", 1080, 1024)),
        Movie(3, "Heat", 1995, Heat, "tt0113277", "/radarr-movies", "Heat (1995)", heatMonitored, 1, [], null, "announced"),
    ];

    private static object[] UhdMovies() =>
    [
        Movie(7, "Pulp Fiction", 1994, PulpFiction, "tt0110912", "/radarr-4k", "Pulp Fiction (1994)", true, 2, [],
            MovieFile("Pulp.Fiction.1994.2160p.UHD.BluRay.x265-GRP.mkv", 19, "Bluray-2160p", 2160, 4096)),
    ];

    private static object Movie(int id, string title, int year, int tmdbId, string imdbId, string rootFolderPath, string folder, bool monitored, int profileId, int[] tags, object? movieFile, string minimumAvailability = "released") => new
    {
        id,
        title,
        originalTitle = title,
        sortTitle = title.ToLowerInvariant(),
        year,
        tmdbId,
        imdbId,
        overview = $"{title}, as Radarr knows it.",
        status = "released",
        runtime = 150,
        certification = "R",
        monitored,
        qualityProfileId = profileId,
        minimumAvailability,
        path = $"{rootFolderPath}/{folder}",
        rootFolderPath,
        folderName = $"{rootFolderPath}/{folder}",
        hasFile = movieFile is not null,
        added = "2024-01-01T00:00:00Z",
        inCinemas = $"{year}-10-14T00:00:00Z",
        tags,
        genres = new[] { "Crime", "Drama" },
        images = new object[]
        {
            new { coverType = "poster", url = $"/MediaCover/{id}/poster.jpg", remoteUrl = $"https://image.tmdb.org/t/p/original/{tmdbId}-poster.jpg" },
            new { coverType = "fanart", url = $"/MediaCover/{id}/fanart.jpg", remoteUrl = $"https://image.tmdb.org/t/p/original/{tmdbId}-fanart.jpg" },
        },
        ratings = new { tmdb = new { votes = 1000, value = 8.5, type = "user" } },
        alternateTitles = new object[] { new { title = title + " (alt)", sourceType = "tmdb" } },
        originalLanguage = new { id = 1, name = "English" },
        movieFile,
    };

    private static object MovieFile(string name, int qualityId, string qualityName, int resolution, long size, object? mediaInfo = null) => new
    {
        id = qualityId * 100,
        relativePath = name,
        size,
        dateAdded = "2024-02-02T00:00:00Z",
        sceneName = Path.GetFileNameWithoutExtension(name),
        releaseGroup = "GRP",
        edition = "",
        indexerFlags = 0,
        quality = new { quality = new { id = qualityId, name = qualityName, source = "bluray", resolution, modifier = "none" }, revision = new { version = 1, real = 0, isRepack = false } },
        languages = new object[] { new { id = 1, name = "English" } },
        mediaInfo,
    };
}
