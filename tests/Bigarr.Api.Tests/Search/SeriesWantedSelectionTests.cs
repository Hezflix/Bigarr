using Bigarr.Api.Features.Search;
using Bigarr.Api.Infrastructure.Decision;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Api.Tests.Metadata;
using Bigarr.Api.Tests.Persistence;
using Bigarr.Domain.Acquisition;
using Bigarr.Domain.Library;
using Bigarr.Domain.Movies;
using Bigarr.Domain.Quality;
using Bigarr.Domain.Tv;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Bigarr.Api.Tests.Search;

/// <summary>Searching chosen episodes reads only their rows: it must queue what the whole Wanted list holds for them, no more, no less.</summary>
public sealed class SeriesWantedSelectionTests : IDisposable
{
    private const int HdtvQualityId = 4;
    private static readonly DateTime Now = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

    private readonly SqliteTestDatabase _database = new();

    /// <summary>The targets by what they are, and whether each is wanted as missing, as cutoff unmet, or not at all.</summary>
    private readonly Dictionary<string, (EpisodeTarget Target, WantedFilter? Kind)> _targets = [];

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task Each_chosen_episode_is_searched_only_when_it_is_wanted()
    {
        await SeedAsync();

        foreach (var (name, (target, kind)) in _targets)
        {
            foreach (var filter in new WantedFilter?[] { null, WantedFilter.Missing, WantedFilter.CutoffUnmet })
            {
                var groups = await GroupsAsync([target.Id], filter);
                if (kind is null || (filter is not null && filter != kind))
                {
                    Assert.True(groups.Count == 0, $"{name} ({filter}) should not be searched");
                    continue;
                }

                Assert.True(groups.Count == 1, $"{name} ({filter}) should be searched");
                Assert.Equal((target.VersionId, target.EpisodeId), (groups[0].VersionId, Assert.Single(groups[0].EpisodeIds)));
            }
        }
    }

    [Fact]
    public async Task A_selection_is_grouped_and_ordered_like_the_whole_list()
    {
        await SeedAsync();
        var all = _targets.Values.Select(t => t.Target.Id).ToList();

        foreach (var filter in new WantedFilter?[] { null, WantedFilter.Missing, WantedFilter.CutoffUnmet })
        {
            var whole = await GroupsAsync(null, filter);
            Assert.Equal(2, whole.Count);
            AssertSame(whole, await GroupsAsync(all, filter));

            // Repeated ids, ids that do not exist, and more ids than SQLite takes parameters.
            AssertSame(whole, await GroupsAsync([.. all, .. all, 0, -1, .. Enumerable.Range(1_000_000, 40_000)], filter));
        }
    }

    [Fact]
    public async Task No_chosen_episode_searches_nothing()
    {
        await SeedAsync();

        Assert.Empty(await GroupsAsync([], null));
        Assert.Empty(await GroupsAsync([999_999], null));
    }

    private static void AssertSame(List<SeriesWantedGroup> expected, List<SeriesWantedGroup> actual)
    {
        Assert.Equal(expected.Select(g => (g.VersionId, g.SeriesId, g.LastSearchAt, g.LatestAirDateUtc)), actual.Select(g => (g.VersionId, g.SeriesId, g.LastSearchAt, g.LatestAirDateUtc)));
        Assert.Equal(expected.Select(g => string.Join(',', g.EpisodeIds)), actual.Select(g => string.Join(',', g.EpisodeIds)));
    }

    private async Task<List<SeriesWantedGroup>> GroupsAsync(List<int>? targetIds, WantedFilter? filter)
    {
        await using var db = _database.CreateContext();
        var service = new SeriesWantedService(
            db, new CustomFormatScorer(db, NullLogger<CustomFormatScorer>.Instance), new EpisodeFileFormatMatches(), Options.Create(new SearchOptions()), new FixedTimeProvider(Now));
        return await service.GroupsAsync(targetIds, filter, CancellationToken.None);
    }

    private async Task SeedAsync()
    {
        await using var db = _database.CreateContext();
        foreach (var (id, name, source) in new[] { (HdtvQualityId, "HDTV-1080p", QualitySource.Tv), (TestData.BlurayQualityId, "Bluray-1080p", QualitySource.Bluray) })
        {
            if (!await db.QualityDefinitions.AnyAsync(q => q.Id == id))
            {
                db.QualityDefinitions.Add(new QualityDefinition { Id = id, Name = name, Source = source, Resolution = 1080 });
            }
        }

        var media = await db.MediaManagement.SingleOrDefaultAsync() ?? db.MediaManagement.Add(new MediaManagementConfig()).Entity;
        media.AlignSeasonGroups = true;
        media.AlignSeasonGroupsSince = Now;

        var root = new RootFolder { Path = "/data/tv", Kind = MediaKind.Series };
        QualityProfile Profile(string name, bool upgrades) => new()
        {
            Name = name,
            PreferredLanguage = "en",
            UpgradeAllowed = upgrades,
            Cutoff = TestData.BlurayQualityId,
            Items = [new QualityProfileItem { QualityIds = [HdtvQualityId], Allowed = true }, new QualityProfileItem { QualityIds = [TestData.BlurayQualityId], Allowed = true }],
        };
        var profile = Profile("Upgrades", true);
        var series = new Bigarr.Domain.Tv.Series { TvdbId = 1, Title = "Show", SortTitle = "show", DefaultRootFolder = root };
        SeriesVersion Version(string name, QualityProfile quality) => new() { Series = series, Name = name, IsDefault = name == "1080p", QualityProfile = quality, RootFolder = root, FolderName = name };
        var main = Version("1080p", profile);
        var second = Version("Second", profile);
        var unmonitored = Version("Unmonitored", profile);
        unmonitored.Monitored = false;
        var oneShot = Version("One shot", profile);
        oneShot.Mode = VersionMode.OneShot;
        var noUpgrades = Version("No upgrades", Profile("No upgrades", false));

        var specials = new Season { Series = series, SeasonNumber = 0 };
        var season = new Season { Series = series, SeasonNumber = 1 };
        var number = 0;
        Episode NewEpisode(DateTime? aired, Season? of = null) =>
            new() { Series = series, Season = of ?? season, TvdbId = 100 + ++number, SeasonNumber = (of ?? season).SeasonNumber, EpisodeNumber = number, Title = $"Episode {number}", AirDateUtc = aired };
        EpisodeTarget Add(string name, WantedFilter? kind, SeriesVersion version, Episode episode, int? quality = null, string group = "MAIN")
        {
            var target = new EpisodeTarget { Version = version, Episode = episode };
            if (quality is { } id)
            {
                target.EpisodeFile = new EpisodeFile { Version = version, RelativePath = $"{name}.mkv", SeasonNumber = episode.SeasonNumber, Size = 1, DateAdded = Now, QualityId = id, ReleaseGroup = group };
            }

            version.Episodes.Add(target);
            _targets.Add(name, (target, kind));
            return target;
        }

        var aired = NewEpisode(Now.AddDays(-10));
        Add("missing", WantedFilter.Missing, main, aired).LastSearchAt = Now.AddDays(-1);
        Add("missing in a second version", WantedFilter.Missing, second, aired);
        Add("missing in an unmonitored version", null, unmonitored, aired);
        Add("missing in a one-shot version", null, oneShot, aired);
        Add("below the cutoff without upgrades", null, noUpgrades, aired, HdtvQualityId);
        Add("below the cutoff in a second version", WantedFilter.CutoffUnmet, second, NewEpisode(Now.AddDays(-9)), HdtvQualityId);
        Add("below the cutoff", WantedFilter.CutoffUnmet, main, NewEpisode(Now.AddDays(-9)), HdtvQualityId);
        for (var i = 1; i <= 3; i++)
        {
            Add($"finished {i}", null, main, NewEpisode(Now.AddDays(-8)), TestData.BlurayQualityId);
        }

        // Its season's group comes from files that were not chosen.
        Add("finished from another group than its season", WantedFilter.CutoffUnmet, main, NewEpisode(Now.AddDays(-7)), TestData.BlurayQualityId, "OTHER");
        Add("unmonitored", null, main, NewEpisode(Now.AddDays(-6))).Monitored = false;
        Add("airing tomorrow", null, main, NewEpisode(Now.AddDays(1)));
        Add("without an air date", null, main, NewEpisode(null));
        Add("special", WantedFilter.Missing, main, NewEpisode(Now.AddDays(-5), specials));
        var film = NewEpisode(Now.AddDays(-5), specials);
        Add("special added as a film", null, main, film);
        var downloading = Add("downloading", null, main, NewEpisode(Now.AddDays(-4)));
        var failed = Add("failed and blocklisted", WantedFilter.Missing, main, NewEpisode(Now.AddDays(-3)));

        db.SeriesVersions.AddRange(main, second, unmonitored, oneShot, noUpgrades);
        await db.SaveChangesAsync();
        var (movie, _) = await TestData.SeedMovieAsync(db);
        db.Add(new SeriesMovieLink { Series = series, Episode = film, Movie = movie });
        var active = TestData.NewGrab();
        active.AddTarget(downloading);
        var over = TestData.NewGrab();
        over.AddTarget(failed);
        over.TransitionTo(GrabState.DownloadFailed);
        db.Grabs.AddRange(active, over);
        db.Blocklist.Add(new BlocklistEntry { Target = failed, SourceTitle = over.ReleaseTitle, CreatedAt = Now });
        await db.SaveChangesAsync();
    }
}
