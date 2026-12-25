using System.Data.Common;
using Bigarr.Api.Features.Search;
using Bigarr.Api.Features.Shadow;
using Bigarr.Api.Infrastructure.Decision;
using Bigarr.Api.Infrastructure.Matching;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Api.Tests.Metadata;
using Bigarr.Api.Tests.Persistence;
using Bigarr.Domain.Acquisition;
using Bigarr.Domain.Library;
using Bigarr.Domain.Movies;
using Bigarr.Domain.Quality;
using Bigarr.Domain.Shadow;
using Bigarr.Domain.Tv;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Show = Bigarr.Domain.Tv.Series;

namespace Bigarr.Api.Tests.Series;

/// <summary>What the RSS pass, the searches and the imports load about shows, on a library of any size.</summary>
public sealed class SeriesTargetsTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 11, 9, 0, 0, 0, DateTimeKind.Utc);

    private readonly SqliteTestDatabase _database = new();
    private readonly EpisodeFileFormatMatches _matches = new(new FixedTimeProvider(Now));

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

    /// <summary>
    /// Everything a match depends on, one change at a time. The show has one format per input (ids 1 to 11); each change
    /// must give what a cache that never saw the file gives, and something else than before.
    /// </summary>
    public static TheoryData<string, int[]> Edits => new()
    {
        { "format edited", [2, 3, 4, 5, 6, 7, 8, 9, 10] },
        { "format added", [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 20] },
        { "format deleted", [1, 2, 3, 4, 5, 6, 7, 8, 9] },
        { "release group", [2, 3, 4, 5, 6, 7, 8, 9, 10] },
        { "release group cleared", [1, 2, 3, 4, 5, 6, 7, 8, 9, 10] },
        { "quality", [1, 4, 5, 6, 7, 8, 9, 10] },
        { "size", [1, 2, 3, 5, 6, 7, 8, 9, 10] },
        { "flags", [1, 2, 3, 4, 6, 7, 8, 9, 10] },
        { "languages", [1, 2, 3, 4, 5, 7, 8, 9, 10] },
        { "media info with its languages", [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11] },
        { "year", [1, 2, 3, 4, 5, 6, 8, 9, 10] },
        { "original language", [1, 2, 3, 4, 5, 6, 7, 9, 10] },
        { "release name", [1, 2, 3, 4, 5, 6, 7, 8, 10] },
        { "file renamed", [1, 2, 3, 4, 5, 6, 7, 8, 9] },
        { "file replaced", [2, 3, 4, 6, 7, 8] },
        { "file replaced under the same id", [2, 3, 4, 6, 7, 8] },
    };

    [Theory]
    [MemberData(nameof(Edits))]
    public async Task A_remembered_match_is_dropped_when_any_of_its_inputs_changes(string edit, int[] expected)
    {
        var show = await SeedAsync("Show", 1, 1, "Show.S01E01.EXTENDED.1080p.BluRay.x264-FLUX");
        await SeedFormatsAsync();
        var before = await FormatsAsync(show.Id);
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8, 9, 10], before);
        Assert.Same(before, await FormatsAsync(show.Id)); // remembered between two passes

        await EditAsync(db => ApplyAsync(db, edit));

        var after = await FormatsAsync(show.Id);
        Assert.Equal(await FormatsAsync(show.Id, new EpisodeFileFormatMatches(new FixedTimeProvider(Now))), after);
        Assert.Equal(expected, after);
        if (edit == "release group cleared")
        {
            Assert.NotSame(before, after); // read again from the name, which says the same
        }
    }

    [Fact]
    public async Task Profile_scores_and_format_names_are_read_at_every_load()
    {
        var show = await SeedAsync("Show", 1, 1, "Show.S01E01.EXTENDED.1080p.BluRay.x264-FLUX");
        await SeedFormatsAsync();
        await EditAsync(async db =>
        {
            (await db.QualityProfiles.SingleAsync()).FormatScores = [new ProfileFormatScore { CustomFormatId = 1, Score = 10 }];
            await db.SaveChangesAsync();
        });
        Assert.Equal((10, "f1"), await ScoreAsync());

        await EditAsync(async db =>
        {
            (await db.QualityProfiles.Include(p => p.FormatScores).SingleAsync()).FormatScores.Single().Score = -5;
            (await db.CustomFormats.SingleAsync(f => f.Id == 1)).Name = "renamed";
            await db.SaveChangesAsync();
        });
        Assert.Equal((-5, "renamed"), await ScoreAsync());

        async Task<(int, string)> ScoreAsync()
        {
            var loaded = (await LoadAsync([show.Id]))[show.Id];
            var context = Assert.Single(loaded.ContextsFor(loaded.Episodes));
            return (Bigarr.Decision.ProfileRanking.FormatScore(context.Profile, context.Episodes!.Slots.Single().File!.CustomFormatIds), context.CustomFormatNames[1]);
        }
    }

    [Fact]
    public async Task Files_forgotten_by_the_wanted_page_are_matched_again()
    {
        var show = await SeedAsync("Show", 1, 1, "Show.S01E01.EXTENDED.1080p.BluRay.x264-FLUX");
        await SeedFormatsAsync();
        var before = await FormatsAsync(show.Id);

        _matches.Retain(new HashSet<int>());

        var after = await FormatsAsync(show.Id);
        Assert.NotSame(before, after);
        Assert.Equal(before, after);
    }

    /// <summary>
    /// The load is several statements. Whatever is written before any one of them, each slot is wholly the file before or
    /// wholly the file after, with that file's own formats, and the next load is the file after.
    /// </summary>
    [Theory]
    [InlineData("import")]
    [InlineData("rename")]
    [InlineData("delete")]
    [InlineData("profile")]
    [InlineData("format")]
    public async Task A_change_during_the_load_never_mixes_two_states(string change)
    {
        var show = await SeedAsync("Show", 1, 3, "Show.S01E01.EXTENDED.1080p.BluRay.x264-FLUX");
        await SeedFormatsAsync();
        await EditAsync(async db =>
        {
            (await db.QualityProfiles.SingleAsync()).FormatScores = [new ProfileFormatScore { CustomFormatId = 1, Score = 1 }];
            await db.SaveChangesAsync();
        });

        var seen = new HashSet<bool>();
        for (var statement = 0; ; statement++)
        {
            var before = await StateAsync(show.Id);
            var gate = new BeforeStatement(statement, () => EditAsync(db => ChangeAsync(db, change, statement)));
            var during = Describe((await LoadAsync([show.Id], gate: gate))[show.Id]);
            if (!gate.Fired)
            {
                Assert.True(statement > 10, "the load has more statements than that");
                break;
            }

            var after = await StateAsync(show.Id);
            Assert.NotEqual(before, after);
            Assert.True(during == before || during == after, $"{change} before statement {statement}\nbefore: {before}\nduring: {during}\nafter:  {after}");
            seen.Add(during == after);
        }

        Assert.Equal(2, seen.Count); // some loads saw the change, some did not
    }

    private async Task<string> StateAsync(int seriesId)
    {
        var remembered = Describe((await LoadAsync([seriesId]))[seriesId]);
        Assert.Equal(Describe((await LoadAsync([seriesId], matches: new EpisodeFileFormatMatches(new FixedTimeProvider(Now))))[seriesId]), remembered);
        return remembered;
    }

    private static string Describe(SeriesTargets show)
    {
        var context = Assert.Single(show.ContextsFor(show.Episodes.OrderBy(e => e.EpisodeNumber).ToList()));
        return string.Join(" | ", context.Episodes!.Slots.Select(s => s.File is { } f
            ? $"E{s.EpisodeNumber} file {((EpisodeTarget)s.Target).EpisodeFileId} q{f.QualityId} v{f.RevisionVersion} {f.ReleaseGroup} [{string.Join(',', f.CustomFormatIds)}] with {string.Join(',', s.FileEpisodeIds)}"
            : $"E{s.EpisodeNumber} missing {((EpisodeTarget)s.Target).EpisodeFileId}")) + $" scores {string.Join(',', context.Profile.FormatScores.Select(f => f.Score))}";
    }

    private static async Task ChangeAsync(BigarrDbContext db, string change, int round)
    {
        var target = await db.EpisodeTargets.Include(t => t.EpisodeFile).OrderBy(t => t.Id).FirstAsync();
        switch (change)
        {
            case "import":
                if (target.EpisodeFile is { } old)
                {
                    db.EpisodeFiles.Remove(old);
                }

                target.EpisodeFile = NewFile(target.VersionId, round % 2 == 0 ? "Show.S01E01.1080p.BluRay.x264-NTb" : "Show.S01E01.EXTENDED.1080p.BluRay.x264-FLUX", 100 + round);
                target.EpisodeFile.Revision = new Revision { Version = 2 + round };
                break;
            case "rename":
                target.EpisodeFile!.RelativePath = round % 2 == 0 ? "plain.mkv" : "Show.renamed.1.mkv";
                break;
            case "delete" when target.EpisodeFile is null:
                // Nothing left to delete: the file comes back first, so every statement sees a change.
                target.EpisodeFile = NewFile(target.VersionId, "Show.S01E01.1080p.BluRay.x264-NTb", 100 + round);
                break;
            case "delete":
                db.EpisodeFiles.Remove(target.EpisodeFile);
                break;
            case "profile":
                (await db.QualityProfiles.Include(p => p.FormatScores).SingleAsync()).FormatScores.Single().Score = 10 + round;
                break;
            case "format":
                (await db.CustomFormats.SingleAsync(f => f.Id == 1)).SpecificationsJson = Specification("ReleaseGroupSpecification", round % 2 == 0 ? "\"value\": \"^(NTb)$\"" : "\"value\": \"^(FLUX)$\"");
                break;
        }

        await db.SaveChangesAsync();
    }

    /// <summary>One format per input, each matching the file <see cref="SeedAsync"/> gives the show; 11 waits for French.</summary>
    private Task SeedFormatsAsync() => EditAsync(async db =>
    {
        string[] specifications =
        [
            Specification("ReleaseGroupSpecification", "\"value\": \"^(FLUX)$\""),
            Specification("SourceSpecification", "\"value\": 9"),
            Specification("ResolutionSpecification", "\"value\": 1080"),
            Specification("SizeSpecification", "\"min\": 1, \"max\": 2"),
            Specification("IndexerFlagSpecification", "\"value\": 1"),
            Specification("LanguageSpecification", "\"value\": 1"),
            Specification("YearSpecification", "\"min\": 2015, \"max\": 2030"),
            Specification("LanguageSpecification", "\"value\": -2"),
            Specification("ReleaseTitleSpecification", "\"value\": \"EXTENDED\""),
            Specification("ReleaseTitleSpecification", "\"value\": \"renamed\""),
            Specification("LanguageSpecification", "\"value\": 2"),
        ];
        db.CustomFormats.AddRange(specifications.Select((s, i) => new CustomFormat { Id = i + 1, Name = $"f{i + 1}", SpecificationsJson = s }));
        db.QualityDefinitions.Add(new QualityDefinition { Id = 4, Name = "HDTV-720p", Source = QualitySource.Tv, Resolution = 720 });
        await db.SaveChangesAsync();
    });

    private static async Task ApplyAsync(BigarrDbContext db, string edit)
    {
        var file = await db.EpisodeFiles.Include(f => f.Version).ThenInclude(v => v.Series).SingleAsync();
        switch (edit)
        {
            case "format edited":
                (await db.CustomFormats.SingleAsync(f => f.Id == 1)).SpecificationsJson = Specification("ReleaseGroupSpecification", "\"value\": \"^(NTb)$\"");
                break;
            case "format added":
                db.CustomFormats.Add(new CustomFormat { Id = 20, Name = "f20", SpecificationsJson = Specification("ReleaseTitleSpecification", "\"value\": \"x264\"") });
                break;
            case "format deleted":
                db.CustomFormats.Remove(await db.CustomFormats.SingleAsync(f => f.Id == 10));
                break;
            case "release group":
                file.ReleaseGroup = "NTb";
                break;
            case "release group cleared":
                file.ReleaseGroup = null;
                break;
            case "quality":
                file.QualityId = 4;
                break;
            case "size":
                file.Size = 5_000_000_000;
                break;
            case "flags":
                file.IndexerFlags = IndexerFlags.Internal;
                break;
            case "languages":
                // No longer English; the original language is Japanese, so format 8 still matches.
                file.Languages = ["Japanese"];
                break;
            case "media info with its languages":
                file.MediaInfo = new MediaInfo();
                file.Languages = ["English", "Japanese", "French"];
                break;
            case "year":
                file.Version.Series.Year = 1999;
                break;
            case "original language":
                file.Version.Series.OriginalLanguage = "de";
                break;
            case "release name":
                file.OriginalReleaseTitle = "Show.S01E01.1080p.BluRay.x264-FLUX";
                break;
            case "file renamed":
                file.RelativePath = "Season 01/Show - S01E01.mkv";
                break;
            default:
                var id = file.Id;
                var target = await db.EpisodeTargets.SingleAsync();
                db.EpisodeFiles.Remove(file);
                await db.SaveChangesAsync();
                var replacement = NewFile(target.VersionId, "Show.S01E01.1080p.BluRay.x264-NTb", 1);
                replacement.Id = edit == "file replaced" ? id + 1 : id;
                db.EpisodeFiles.Add(replacement);
                target.EpisodeFile = replacement;
                break;
        }

        await db.SaveChangesAsync();
    }

    private static EpisodeFile NewFile(int versionId, string release, int number) => new()
    {
        VersionId = versionId,
        RelativePath = $"{release}.{number}.mkv",
        SeasonNumber = 1,
        Size = 1_500_000_000,
        QualityId = TestData.BlurayQualityId,
        OriginalReleaseTitle = release,
        ReleaseGroup = release.Split('-')[^1],
        Languages = ["English", "Japanese"],
    };

    /// <summary>Runs an action just before the nth statement of a load.</summary>
    private sealed class BeforeStatement(int statement, Func<Task> action) : DbCommandInterceptor
    {
        private int _next;

        public bool Fired { get; private set; }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (_next++ == statement)
            {
                Fired = true;
                await action();
            }

            return result;
        }
    }

    private async Task<IReadOnlyList<int>> FormatsAsync(int seriesId, EpisodeFileFormatMatches? matches = null)
    {
        var show = (await LoadAsync([seriesId], matches: matches))[seriesId];
        return show.Slot(show.Versions.Single().Id, show.Episodes.Single().Id)!.File!.CustomFormatIds;
    }

    private async Task<Dictionary<int, SeriesTargets>> LoadAsync(int[] seriesIds, bool shadow = false, EpisodeFileFormatMatches? matches = null, IInterceptor? gate = null)
    {
        using var db = gate is null ? _database.CreateContext() : _database.CreateContext(gate);
        var factory = new SeriesTargetsFactory(
            db, new CustomFormatScorer(db, NullLogger<CustomFormatScorer>.Instance), matches ?? _matches, Options.Create(new ShadowOptions { Enabled = shadow }), new FixedTimeProvider(Now));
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

        var show = new Show { TvdbId = tvdbId, Title = title, SortTitle = title, Year = 2020, OriginalLanguage = "ja", DefaultRootFolder = root };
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
                    RelativePath = $"Show.renamed.{number}.mkv",
                    SeasonNumber = 1,
                    Size = 1_500_000_000,
                    QualityId = TestData.BlurayQualityId,
                    OriginalReleaseTitle = release,
                    ReleaseGroup = release.Split('-')[^1],
                    Languages = ["English", "Japanese"],
                    IndexerFlags = IndexerFlags.Freeleech,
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
