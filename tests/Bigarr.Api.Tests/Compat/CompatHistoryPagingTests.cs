using System.Net.Http.Json;
using System.Text.Json;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Api.Tests.Auth;
using Bigarr.Domain.History;
using Bigarr.Domain.Tv;
using Microsoft.Extensions.DependencyInjection;
using static Bigarr.Api.Tests.Compat.CompatTestHelpers;

namespace Bigarr.Api.Tests.Compat;

/// <summary>
/// <c>/api/v3/history</c> is sorted, counted and paged by the database: pages, order and totals must be what an in-memory
/// pass over the same events gives, for both directions, the key's view, the filters and the edges.
/// </summary>
public sealed class CompatHistoryPagingTests(BigarrApiFactory factory) : IClassFixture<BigarrApiFactory>
{
    private static readonly HistoryEventType[] Types =
        [HistoryEventType.Grabbed, HistoryEventType.Imported, HistoryEventType.Upgraded, HistoryEventType.DownloadFailed, HistoryEventType.Blocklisted];

    private sealed record Seeded(int Id, int? Target, HistoryEventType Type, DateTime At);

    [Fact]
    public async Task Pages_order_and_totals_match_the_whole_journal_sorted_in_memory()
    {
        var session = await SessionAsync(factory);
        var (hd, uhd, root) = await SetupAsync(session);
        var (plain, _) = await KeyClientAsync(factory, session, "paging-plain", "default");
        var (seerr4k, _) = await KeyClientAsync(factory, session, "paging-4k", "version:4k");
        var (bazarr, _) = await KeyClientAsync(factory, session, "paging-all", "all");

        // Film one has two versions (1080p default, 4k); film two only the default one.
        var film1Hd = await AddAsync(plain, SeerrAdd(603, "The Matrix", 1999, hd, root.Path));
        var film1Uhd = await AddAsync(seerr4k, SeerrAdd(603, "The Matrix", 1999, uhd, root.Path));
        var film2Hd = await AddAsync(plain, SeerrAdd(27205, "Inception", 2010, hd, root.Path));

        // Ties on the date (every third event shares its neighbour's minute) exercise the id tie-break.
        var origin = new DateTime(2026, 3, 1, 12, 0, 0, DateTimeKind.Utc);
        var targets = new int?[] { film1Hd, film1Hd, film1Uhd, film2Hd, null, film2Hd };
        var seeded = new List<Seeded>();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BigarrDbContext>();
            for (var i = 0; i < 90; i++)
            {
                var target = targets[i % targets.Length];
                var e = new HistoryEvent { TargetId = target, EventType = Types[i % Types.Length], SourceTitle = $"Release.{i}.1080p.WEB-DL-GRP", CreatedAt = origin.AddMinutes(i - i / 3) };
                db.History.Add(e);
                seeded.Add(new Seeded(0, target, e.EventType, e.CreatedAt));
            }

            await db.SaveChangesAsync();
            seeded = db.History.Where(h => h.CreatedAt >= origin).AsEnumerable().Select(h => new Seeded(h.Id, h.TargetId, h.EventType, h.CreatedAt)).ToList();
        }

        string Name(HistoryEventType t) => Features.Compat.Radarr.HistoryEndpoints.EventType(t);

        async Task CheckAsync(HttpClient client, string query, IEnumerable<Seeded> universe, bool ascending, int page, int pageSize)
        {
            var all = ascending ? universe.OrderBy(s => s.At).ThenBy(s => s.Id).ToList() : universe.OrderByDescending(s => s.At).ThenByDescending(s => s.Id).ToList();
            var direction = ascending ? "ascending" : "descending";
            var body = await (await client.GetAsync($"/radarr/api/v3/history?page={page}&pageSize={pageSize}&sortKey=date&sortDirection={direction}{query}")).ReadJsonAsync();
            Assert.Equal(all.Count, body.GetProperty("totalRecords").GetInt32());
            Assert.Equal(page, body.GetProperty("page").GetInt32());
            Assert.Equal(pageSize, body.GetProperty("pageSize").GetInt32());
            var expected = all.Skip((page - 1) * pageSize).Take(pageSize).Select(s => s.Id).ToList();
            Assert.Equal(expected, body.GetProperty("records").EnumerateArray().Select(r => r.GetProperty("id").GetInt32()).ToList());
        }

        var mine = seeded.Where(s => s.Target is not null).ToList();
        var viewDefault = mine.Where(s => s.Target == film1Hd || s.Target == film2Hd).ToList();
        var only4k = mine.Where(s => s.Target == film1Uhd).ToList();

        // Every line of the "all" key, several pages, both directions, including the short last page and one past the end.
        foreach (var ascending in new[] { false, true })
        {
            foreach (var page in new[] { 1, 2, 3, 4 })
            {
                await CheckAsync(bazarr, string.Empty, mine, ascending, page, 25);
            }
        }

        // Views: the default key never sees the 4k line, the 4k key only its own.
        await CheckAsync(plain, string.Empty, viewDefault, false, 2, 20);
        await CheckAsync(seerr4k, string.Empty, only4k, true, 1, 20);

        // Filters: the Radarr numeric type and its name, one version, a list of versions, and a type that maps to two of ours.
        await CheckAsync(bazarr, $"&eventType=1&movieIds={film1Hd}", mine.Where(s => s.Target == film1Hd && s.Type == HistoryEventType.Grabbed), false, 1, 50);
        await CheckAsync(bazarr, "&eventType=downloadFolderImported", mine.Where(s => Name(s.Type) == "downloadFolderImported"), false, 2, 10);
        await CheckAsync(bazarr, $"&movieIds={film1Uhd},{film2Hd}", mine.Where(s => s.Target == film1Uhd || s.Target == film2Hd), true, 1, 15);

        // Asking for a line the key does not see matches nothing; it does not widen to the whole view.
        await CheckAsync(plain, $"&movieIds={film1Uhd}", [], false, 1, 20);

        // A page past the end is empty but keeps the total; paging parameters are clamped.
        var past = await (await bazarr.GetAsync("/radarr/api/v3/history?page=99&pageSize=25")).ReadJsonAsync();
        Assert.Equal(mine.Count, past.GetProperty("totalRecords").GetInt32());
        Assert.Empty(past.GetProperty("records").EnumerateArray());
        var clamped = await (await bazarr.GetAsync("/radarr/api/v3/history?page=0&pageSize=5000")).ReadJsonAsync();
        Assert.Equal(1, clamped.GetProperty("page").GetInt32());
        Assert.Equal(1000, clamped.GetProperty("pageSize").GetInt32());
        Assert.Equal(mine.Count, clamped.GetProperty("records").GetArrayLength());

        // The per-movie variant: newest first, type filter applied by the database.
        var movie = await (await bazarr.GetAsync($"/radarr/api/v3/history/movie?movieId={film1Hd}&eventType=1")).ReadJsonAsync();
        Assert.Equal(
            mine.Where(s => s.Target == film1Hd && s.Type == HistoryEventType.Grabbed).OrderByDescending(s => s.At).ThenByDescending(s => s.Id).Select(s => s.Id),
            movie.EnumerateArray().Select(r => r.GetProperty("id").GetInt32()));
    }

    [Fact]
    public async Task Sonarr_history_of_episodes_matches_their_events_sorted_in_memory()
    {
        var session = await SessionAsync(factory);
        var (hd, _, root) = await SetupAsync(session);
        var (plain, _) = await KeyClientAsync(factory, session, "episodes-plain", "default");
        var (only4k, _) = await KeyClientAsync(factory, session, "episodes-4k", "version:4k");
        var (all, _) = await KeyClientAsync(factory, session, "episodes-all", "all");

        // Two episodes, each wanted by two versions; the third has no event.
        List<EpisodeTarget> targets;
        List<Seeded> seeded;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BigarrDbContext>();
            var show = new Bigarr.Domain.Tv.Series { TvdbId = 990001, Title = "Paging", SortTitle = "paging", DefaultRootFolderId = root.Id };
            var season = new Season { Series = show, SeasonNumber = 1 };
            var episodes = Enumerable.Range(1, 3).Select(n => new Episode { Series = show, Season = season, TvdbId = 990100 + n, SeasonNumber = 1, EpisodeNumber = n, Title = $"Episode {n}" }).ToList();
            var versions = new[] { "1080p", "4k" }.Select(name => new SeriesVersion { Series = show, Name = name, IsDefault = name == "1080p", QualityProfileId = hd, RootFolderId = root.Id, FolderName = "Paging" }).ToList();
            targets = versions.SelectMany(v => episodes.Select(e => new EpisodeTarget { Version = v, Episode = e })).ToList();
            db.EpisodeTargets.AddRange(targets);
            await db.SaveChangesAsync();

            // Ties on the date, as above; every fifth event has no target and must never show.
            var origin = new DateTime(2025, 3, 1, 12, 0, 0, DateTimeKind.Utc);
            var withEvents = targets.Where(t => t.Episode.EpisodeNumber < 3).ToList();
            var events = Enumerable.Range(0, 80).Select(i => new HistoryEvent
            {
                TargetId = i % 5 == 4 ? null : withEvents[i % withEvents.Count].Id,
                EventType = Types[i / 4 % Types.Length],
                SourceTitle = $"Paging.{i}.1080p.WEB-DL-GRP",
                CreatedAt = origin.AddMinutes(i - i / 3),
            }).ToList();
            db.History.AddRange(events);
            await db.SaveChangesAsync();
            seeded = events.Select(e => new Seeded(e.Id, e.TargetId, e.EventType, e.CreatedAt)).ToList();
        }

        async Task CheckAsync(HttpClient client, string query, Func<EpisodeTarget, bool> asked, bool grabsOnly = false, bool ascending = false, int page = 1, int pageSize = 20)
        {
            var ids = targets.Where(asked).Select(t => t.Id).ToHashSet();
            var mine = seeded.Where(s => s.Target is { } t && ids.Contains(t) && (!grabsOnly || s.Type == HistoryEventType.Grabbed));
            var expected = (ascending ? mine.OrderBy(s => s.At).ThenBy(s => s.Id) : mine.OrderByDescending(s => s.At).ThenByDescending(s => s.Id)).Select(s => s.Id).ToList();
            var direction = ascending ? "ascending" : "descending";
            var body = await (await client.GetAsync($"/sonarr/api/v3/history?page={page}&pageSize={pageSize}&sortDirection={direction}{query}")).ReadJsonAsync();
            Assert.Equal(expected.Count, body.GetProperty("totalRecords").GetInt32());
            Assert.Equal(page, body.GetProperty("page").GetInt32());
            Assert.Equal(pageSize, body.GetProperty("pageSize").GetInt32());
            Assert.Equal(expected.Skip((page - 1) * pageSize).Take(pageSize), body.GetProperty("records").EnumerateArray().Select(r => r.GetProperty("id").GetInt32()));
        }

        var (one, two, silent) = (targets[0].EpisodeId, targets[1].EpisodeId, targets[2].EpisodeId);
        var (hdLine, uhdLine) = (targets[0].VersionId, targets[3].VersionId);

        // The view still applies: the default key reads the 1080p line, the 4k key its own, "all" both.
        await CheckAsync(plain, $"&eventType=1&episodeId={one}", t => t.EpisodeId == one && t.VersionId == hdLine, grabsOnly: true);
        await CheckAsync(only4k, $"&episodeId={one}", t => t.EpisodeId == one && t.VersionId == uhdLine);
        await CheckAsync(all, $"&eventType=1&episodeId={one}", t => t.EpisodeId == one, grabsOnly: true);

        // Several episodes, both directions, over pages; then narrowed to one line.
        foreach (var ascending in new[] { false, true })
        {
            foreach (var page in new[] { 1, 2, 9 })
            {
                await CheckAsync(all, $"&episodeIds={one},{two}", t => t.EpisodeId == one || t.EpisodeId == two, ascending: ascending, page: page, pageSize: 25);
            }
        }

        await CheckAsync(all, $"&seriesId={uhdLine}&episodeId={two}", t => t.EpisodeId == two && t.VersionId == uhdLine);

        // Nothing to find is an empty page, never the whole journal: no event, an unknown episode, a line outside the view.
        await CheckAsync(all, $"&episodeId={silent}", t => t.EpisodeId == silent);
        await CheckAsync(all, "&eventType=1&episodeId=99999999", _ => false);
        await CheckAsync(all, "&episodeId=99999999", _ => false, page: 3, pageSize: 7);
        await CheckAsync(plain, $"&seriesId={uhdLine}&episodeId={one}", _ => false);

        // Without an episode id the line is still read through the view.
        await CheckAsync(all, $"&seriesId={uhdLine}", t => t.VersionId == uhdLine, pageSize: 50);
    }

    [Fact]
    public async Task An_empty_journal_gives_an_empty_page()
    {
        var session = await SessionAsync(factory);
        var (bazarr, _) = await KeyClientAsync(factory, session, "paging-empty", "all");
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BigarrDbContext>();
        db.History.RemoveRange(db.History);
        await db.SaveChangesAsync();

        var body = await (await bazarr.GetAsync("/radarr/api/v3/history?page=1&pageSize=20")).ReadJsonAsync();
        Assert.Equal(0, body.GetProperty("totalRecords").GetInt32());
        Assert.Empty(body.GetProperty("records").EnumerateArray());
    }

    private static async Task<int> AddAsync(HttpClient client, object body)
    {
        var response = await client.PostAsJsonAsync("/radarr/api/v3/movie", body);
        Assert.True(response.IsSuccessStatusCode);
        return (await response.ReadJsonAsync()).GetProperty("id").GetInt32();
    }
}
