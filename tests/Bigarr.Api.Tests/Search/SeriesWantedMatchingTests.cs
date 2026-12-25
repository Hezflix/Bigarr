using Bigarr.Api.Features.Search;
using Bigarr.Api.Infrastructure.Decision;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Api.Tests.Metadata;
using Bigarr.Api.Tests.Persistence;
using Bigarr.Decision.CustomFormats;
using Bigarr.Domain.Acquisition;
using Bigarr.Domain.Library;
using Bigarr.Domain.Quality;
using Bigarr.Domain.Tv;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Bigarr.Api.Tests.Search;

/// <summary>The series Wanted list matches many unknown files on several threads: same answer as one by one, and it can be cancelled.</summary>
public sealed class SeriesWantedMatchingTests : IDisposable
{
    private const int SeriesCount = 12;
    private const int EpisodesPerSeries = 50;
    private static readonly DateTime Now = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly QualityDefinition Bluray = new() { Id = TestData.BlurayQualityId, Name = "Bluray-1080p", Source = QualitySource.Bluray, Resolution = 1080 };

    private readonly SqliteTestDatabase _database = new();

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task Matching_together_gives_the_rows_and_scores_of_matching_one_by_one()
    {
        await SeedAsync();

        // One series has too few files to share the work, all of them have enough.
        var oneByOne = new List<SeriesWantedItemResponse>();
        for (var id = 1; id <= SeriesCount; id++)
        {
            oneByOne.AddRange(await WantedAsync(id));
        }

        var together = await WantedAsync(null);

        Assert.Equal(oneByOne.OrderBy(i => i.TargetId), together.OrderBy(i => i.TargetId));
        Assert.Contains(together, i => i.CurrentScore == -90); // BAD group, x265
        Assert.Contains(together, i => i.CurrentScore == -100); // BAD group, x264
        Assert.Contains(together, i => i.AlignTo == "MAIN"); // finished, but not from its season's group
        Assert.True(together.Count < SeriesCount * EpisodesPerSeries);

        // The first two episodes of each series share one file from BAD.
        var shared = together.Where(i => i.EpisodeNumber <= 2).GroupBy(i => i.SeriesId).ToList();
        Assert.Equal(SeriesCount, shared.Count);
        Assert.All(shared, g => Assert.Equal([-100, -100], g.Select(i => i.CurrentScore)));
    }

    [Fact]
    public async Task A_cancelled_request_stops_matching()
    {
        const int files = 20_000;
        var matches = new EpisodeFileFormatMatches();
        var rows = Enumerable.Range(1, files).Select(i => new EpisodeFileRow(
            i, Bluray.Id, $"Show.S01E{i}.1080p.BluRay.x264-MAIN", $"Show - S01E{i}.mkv", 1, IndexerFlags.None, ["English"], "MAIN", 2020, "en")).ToList();
        using var cancelled = new CancellationTokenSource();

        var matching = Task.Run(() => matches.MatchAhead(rows, new Dictionary<int, QualityDefinition> { [Bluray.Id] = Bluray }, CustomFormatCalculator.Empty, "formats", cancelled.Token));
        SpinWait.SpinUntil(() => matches.Count > 0 || matching.IsCompleted);
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => matching);
        Assert.InRange(matches.Count, 1, files - 1);
    }

    private async Task<List<SeriesWantedItemResponse>> WantedAsync(int? seriesId)
    {
        await using var db = _database.CreateContext();
        var service = new SeriesWantedService(
            db, new CustomFormatScorer(db, NullLogger<CustomFormatScorer>.Instance), new EpisodeFileFormatMatches(), Options.Create(new SearchOptions()), new FixedTimeProvider(Now));
        var items = new List<SeriesWantedItemResponse>();
        for (var page = 1; ; page++)
        {
            var response = await service.PageAsync(null, seriesId, page, 200, CancellationToken.None);
            items.AddRange(response.Items);
            if (items.Count >= response.Total)
            {
                return items;
            }
        }
    }

    private async Task SeedAsync()
    {
        await using var db = _database.CreateContext();
        if (!await db.QualityDefinitions.AnyAsync(q => q.Id == Bluray.Id))
        {
            db.QualityDefinitions.Add(new QualityDefinition { Id = Bluray.Id, Name = Bluray.Name, Source = Bluray.Source, Resolution = Bluray.Resolution });
        }

        var media = await db.MediaManagement.SingleOrDefaultAsync() ?? db.MediaManagement.Add(new MediaManagementConfig()).Entity;
        media.AlignSeasonGroups = true;
        media.AlignSeasonGroupsSince = Now;
        var root = new RootFolder { Path = "/data/tv", Kind = MediaKind.Series };
        var profile = new QualityProfile
        {
            Name = "Scored",
            PreferredLanguage = "en",
            Cutoff = Bluray.Id,
            Items = [new QualityProfileItem { QualityIds = [Bluray.Id], Allowed = true }],
            FormatScores =
            [
                new ProfileFormatScore { CustomFormat = Format("Bad group", "ReleaseGroupSpecification", "^BAD$"), Score = -100 },
                new ProfileFormatScore { CustomFormat = Format("x265", "ReleaseTitleSpecification", "x265"), Score = 10 },
            ],
        };
        for (var s = 1; s <= SeriesCount; s++)
        {
            var series = new Bigarr.Domain.Tv.Series { Id = s, TvdbId = 1000 + s, Title = $"Show {s}", SortTitle = $"show {s}", DefaultRootFolder = root };
            var season = new Season { Series = series, SeasonNumber = 1 };
            var version = new SeriesVersion { Series = series, Name = "1080p", IsDefault = true, QualityProfile = profile, RootFolder = root, FolderName = series.Title };
            EpisodeFile? file = null;
            for (var e = 1; e <= EpisodesPerSeries; e++)
            {
                if (e != 2)
                {
                    var group = e == 1 || e % 5 == 0 ? "BAD" : e % 7 == 0 ? "OTHER" : "MAIN";
                    var codec = e % 2 == 0 ? "x265" : "x264";
                    file = new EpisodeFile
                    {
                        Version = version,
                        RelativePath = $"Season 01/Show {s} - S01E{e:00}.mkv",
                        SeasonNumber = 1,
                        Size = 1_000_000_000,
                        DateAdded = Now,
                        QualityId = Bluray.Id,
                        ReleaseGroup = group,
                        OriginalReleaseTitle = $"Show.{s}.S01E{e:00}.1080p.BluRay.{codec}-{group}",
                    };
                }

                var episode = new Episode { Series = series, Season = season, TvdbId = (s * 1000) + e, SeasonNumber = 1, EpisodeNumber = e, Title = $"Episode {e}", AirDateUtc = Now.AddDays(-e) };
                version.Episodes.Add(new EpisodeTarget { Version = version, Episode = episode, EpisodeFile = file });
            }

            db.SeriesVersions.Add(version);
        }

        await db.SaveChangesAsync();
    }

    private static CustomFormat Format(string name, string implementation, string pattern) => new()
    {
        Name = name,
        SpecificationsJson = $$"""[{ "name": "{{name}}", "implementation": "{{implementation}}", "fields": { "value": "{{pattern}}" } }]""",
    };
}
