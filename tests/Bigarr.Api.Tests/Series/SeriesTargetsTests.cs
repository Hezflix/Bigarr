using Bigarr.Api.Features.Search;
using Bigarr.Api.Features.Shadow;
using Bigarr.Api.Infrastructure.Decision;
using Bigarr.Api.Infrastructure.Matching;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Api.Tests.Metadata;
using Bigarr.Api.Tests.Persistence;
using Bigarr.Domain.Acquisition;
using Bigarr.Domain.Library;
using Bigarr.Domain.Quality;
using Bigarr.Domain.Shadow;
using Bigarr.Domain.Tv;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Show = Bigarr.Domain.Tv.Series;

namespace Bigarr.Api.Tests.Series;

/// <summary>What the RSS pass, the searches and the imports load about shows, on a library of any size.</summary>
public sealed class SeriesTargetsTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 11, 9, 0, 0, 0, DateTimeKind.Utc);

    private readonly SqliteTestDatabase _database = new();
    private readonly EpisodeFileFormatMatches _matches = new();

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task More_targets_than_sqlite_takes_parameters_still_load_with_their_blocklist_grabs_and_picks()
    {
        const int episodes = 33_000; // SQLite takes 32,766 parameters at most
        var show = await SeedAsync("Endless", 1, episodes);
        int[] targets;
        using (var db = _database.CreateContext())
        {
            targets = await db.EpisodeTargets.OrderBy(t => t.Id).Select(t => t.Id).ToArrayAsync();
            db.Blocklist.Add(new BlocklistEntry { TargetId = targets[^1], SourceTitle = "Endless.S01E33000.1080p.BluRay.x264-BAD" });
            db.Grabs.Add(NewGrab(targets[^2], active: true));
            db.Grabs.Add(NewGrab(targets[^3], active: false));
            db.SeriesShadowPicks.Add(NewPick(show, targets[^4], "Endless.S01E32997.1080p.BluRay.x264-OLD", Now.AddDays(-2)));
            db.SeriesShadowPicks.Add(NewPick(show, targets[^4], "Endless.S01E32997.1080p.BluRay.x264-NEW", Now.AddDays(-1)));
            db.SeriesShadowPicks.Add(NewPick(show, targets[^4], "Endless.S01E32997.1080p.BluRay.x264-LATER", Now.AddDays(1)));
            await db.SaveChangesAsync();
        }

        var loaded = (await LoadAsync([show.Id], shadow: true))[show.Id];

        var last = loaded.Episodes.OrderBy(e => e.EpisodeNumber).TakeLast(4).ToList();
        Assert.Equal(episodes, loaded.Episodes.Count);
        Assert.Equal("Endless.S01E33000.1080p.BluRay.x264-BAD", Assert.Single(Assert.Single(loaded.ContextsFor([last[3]])).Blocklist).SourceTitle);
        Assert.Empty(Assert.Single(loaded.ContextsFor([last[2]])).Blocklist);
        var versionId = loaded.Versions.Single().Id;
        Assert.Equal([false, false, true, false], last.Select(e => loaded.Slot(versionId, e.Id)!.HasActiveGrab));
        Assert.Equal("NEW", loaded.Slot(versionId, last[0].Id)!.File!.ReleaseGroup);
        Assert.Null(loaded.Slot(versionId, last[1].Id)!.File);
    }

    [Fact]
    public async Task Each_show_gets_its_own_blocklist_and_active_grabs()
    {
        var first = await SeedAsync("First", 1, 1);
        var second = await SeedAsync("Second", 2, 1);
        var other = await SeedAsync("Other", 3, 1);
        using (var db = _database.CreateContext())
        {
            foreach (var target in await db.EpisodeTargets.Include(t => t.Version).ToListAsync())
            {
                db.Blocklist.Add(new BlocklistEntry { TargetId = target.Id, SourceTitle = $"blocked for {target.Version.SeriesId}" });
                db.Grabs.Add(NewGrab(target.Id, active: target.Version.SeriesId != first.Id));
            }

            await db.SaveChangesAsync();
        }

        var loaded = await LoadAsync([first.Id, second.Id]);

        Assert.Equal([first.Id, second.Id], loaded.Keys.Order());
        foreach (var show in loaded.Values)
        {
            var context = Assert.Single(show.ContextsFor(show.Episodes));
            Assert.Equal($"blocked for {show.Series.Id}", Assert.Single(context.Blocklist).SourceTitle);
            Assert.Equal(show.Series.Id == second.Id, context.HasActiveGrab);
        }

        Assert.DoesNotContain(other.Id, loaded.Keys);
    }

    [Fact]
    public async Task An_edited_format_file_or_show_is_matched_again()
    {
        var show = await SeedAsync("Show", 1, 1, "Show.S01E01.1080p.BluRay.x264-FLUX");
        using (var db = _database.CreateContext())
        {
            db.CustomFormats.Add(new CustomFormat { Id = 1, Name = "Tier", SpecificationsJson = Specification("ReleaseGroupSpecification", "\"value\": \"^(FLUX)$\"") });
            db.CustomFormats.Add(new CustomFormat { Id = 2, Name = "Recent", SpecificationsJson = Specification("YearSpecification", "\"min\": 2015, \"max\": 2030") });
            await db.SaveChangesAsync();
        }

        var first = await FormatsAsync(show.Id);
        Assert.Equal([1], first);
        Assert.Same(first, await FormatsAsync(show.Id)); // remembered between two passes

        await EditAsync(db => db.CustomFormats.Where(f => f.Id == 1).ExecuteUpdateAsync(s => s.SetProperty(f => f.SpecificationsJson, Specification("ReleaseGroupSpecification", "\"value\": \"^(NTb)$\""))));
        Assert.Empty(await FormatsAsync(show.Id));

        await EditAsync(db => db.EpisodeFiles.ExecuteUpdateAsync(s => s.SetProperty(f => f.ReleaseGroup, "NTb")));
        Assert.Equal([1], await FormatsAsync(show.Id));

        await EditAsync(db => db.Series.ExecuteUpdateAsync(s => s.SetProperty(x => x.Year, 2020)));
        Assert.Equal([1, 2], await FormatsAsync(show.Id));

        // The Wanted page forgets the files it no longer lists: the next pass matches them again.
        _matches.Retain(new HashSet<int>());
        Assert.Equal([1, 2], await FormatsAsync(show.Id));
    }

    private async Task<IReadOnlyList<int>> FormatsAsync(int seriesId)
    {
        var show = (await LoadAsync([seriesId]))[seriesId];
        return show.Slot(show.Versions.Single().Id, show.Episodes.Single().Id)!.File!.CustomFormatIds;
    }

    private async Task<Dictionary<int, SeriesTargets>> LoadAsync(int[] seriesIds, bool shadow = false)
    {
        using var db = _database.CreateContext();
        var factory = new SeriesTargetsFactory(
            db, new CustomFormatScorer(db, NullLogger<CustomFormatScorer>.Instance), _matches, Options.Create(new ShadowOptions { Enabled = shadow }), new FixedTimeProvider(Now));
        return await factory.LoadAsync(seriesIds, Now, CancellationToken.None);
    }

    private async Task EditAsync(Func<BigarrDbContext, Task> edit)
    {
        using var db = _database.CreateContext();
        await edit(db);
    }

    /// <summary>A show with one version and one season of <paramref name="episodes"/> episodes, each with a file when a release is given.</summary>
    private async Task<Show> SeedAsync(string title, int tvdbId, int episodes, string? release = null)
    {
        using var db = _database.CreateContext();
        db.ChangeTracker.AutoDetectChangesEnabled = false;
        var root = await db.RootFolders.FirstOrDefaultAsync() ?? new RootFolder { Path = "/data/tv", Kind = MediaKind.Series };
        var profile = await db.QualityProfiles.FirstOrDefaultAsync() ?? new QualityProfile { Name = "Series HD", Kind = ProfileKind.Series, PreferredLanguage = "en", Cutoff = TestData.BlurayQualityId };
        if (!await db.QualityDefinitions.AnyAsync())
        {
            db.QualityDefinitions.Add(new QualityDefinition { Id = TestData.BlurayQualityId, Name = "Bluray-1080p", Source = QualitySource.Bluray, Resolution = 1080 });
        }

        var show = new Show { TvdbId = tvdbId, Title = title, SortTitle = title, DefaultRootFolder = root };
        var season = new Season { Series = show, SeasonNumber = 1 };
        var version = new SeriesVersion { Series = show, Name = "1080p", IsDefault = true, QualityProfile = profile, RootFolder = root, FolderName = title };
        for (var number = 1; number <= episodes; number++)
        {
            db.EpisodeTargets.Add(new EpisodeTarget
            {
                Version = version,
                Episode = new Episode { Series = show, Season = season, SeasonNumber = 1, EpisodeNumber = number, Title = $"Episode {number}" },
                EpisodeFile = release is null ? null : new EpisodeFile
                {
                    Version = version,
                    RelativePath = $"{release}.{number}.mkv",
                    SeasonNumber = 1,
                    Size = 1_500_000_000,
                    QualityId = TestData.BlurayQualityId,
                    OriginalReleaseTitle = release,
                    ReleaseGroup = release.Split('-')[^1],
                    Languages = ["English"],
                },
            });
        }

        await db.SaveChangesAsync();
        return show;
    }

    private static Grab NewGrab(int targetId, bool active) => new() { ReleaseTitle = "release", Targets = [new GrabTarget { TargetId = targetId, Active = active }] };

    private static SeriesShadowPick NewPick(Show show, int targetId, string release, DateTime at) => new()
    {
        SeriesId = show.Id,
        SeriesTitle = show.Title,
        VersionName = "1080p",
        Trigger = "rss",
        PickedAt = at,
        LastPickedAt = at,
        ReleaseTitle = release,
        ReleaseGuid = release,
        ReleaseGroup = release.Split('-')[^1],
        QualityId = TestData.BlurayQualityId,
        Episodes = [new SeriesShadowPickEpisode { TargetId = targetId, SeasonNumber = 1, EpisodeNumber = 1 }],
    };

    private static string Specification(string implementation, string fields) =>
        $$"""[{"name":"s","implementation":"{{implementation}}","negate":false,"required":false,"fields":{ {{fields}} } }]""";
}
