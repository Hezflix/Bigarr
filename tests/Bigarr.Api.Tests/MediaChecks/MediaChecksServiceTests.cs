using System.Data.Common;
using Bigarr.Api.Features.MediaChecks;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Api.Tests.Metadata;
using Bigarr.Api.Tests.Persistence;
using Bigarr.Domain.Library;
using Bigarr.Domain.Movies;
using Bigarr.Domain.Quality;
using Bigarr.Domain.Tv;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Bigarr.Api.Tests.MediaChecks;

/// <summary>The media checks: codecs and release groups mixed inside a season, codecs mixed across seasons, popular films in H.264.</summary>
public sealed class MediaChecksServiceTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);

    private readonly SqliteTestDatabase _database = new();

    private int _nextTvdb = 1000;

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task A_season_mixing_h264_and_hevc_is_listed_with_the_odd_episodes_while_x264_and_h264_count_as_one_codec()
    {
        await using (var db = _database.CreateContext())
        {
            var show = await SeriesAsync(db, "Mixed Show");
            AddFile(db, show, 1, [1], "x264", "GRP");
            AddFile(db, show, 1, [2], "h265", "GRP");
            AddFile(db, show, 1, [3, 4], "x264", "GRP");
            AddFile(db, show, 2, [1], "x264", "GRP");
            AddFile(db, show, 2, [2], "h264", "GRP");
            AddFile(db, show, 2, [3], null, "GRP");
            AddFile(db, show, 0, [1], "x265", "GRP");
            AddFile(db, show, 0, [2], "x264", "GRP");
            await db.SaveChangesAsync();
        }

        await using var read = _database.CreateContext();
        var result = await Service(read).SeasonCodecsAsync(CancellationToken.None);

        var season = Assert.Single(result.Items);
        Assert.Equal("Mixed Show", season.Series.Title);
        Assert.Equal(1, season.SeasonNumber);
        Assert.Equal([B("h264", 2, [1, 3, 4]), B("h265", 1, [2])], season.Buckets, BucketComparer.Instance);
        Assert.All(season.Buckets, b => Assert.Equal(b.Episodes.Count, b.EpisodeIds.Distinct().Count()));
        Assert.Equal(1, result.FilesWithoutMediaInfo);
    }

    [Fact]
    public async Task A_season_from_two_release_groups_is_listed_but_an_unknown_group_alone_does_not_count()
    {
        await using (var db = _database.CreateContext())
        {
            var show = await SeriesAsync(db, "Groups Show");
            AddFile(db, show, 1, [1], "x265", "NTb");
            AddFile(db, show, 1, [2], "x265", "ntb");
            AddFile(db, show, 1, [3], "x265", "FLUX");
            AddFile(db, show, 1, [4], "x265", null);
            AddFile(db, show, 2, [1], "x265", "NTb");
            AddFile(db, show, 2, [2], "x265", null);
            await db.SaveChangesAsync();
        }

        await using var read = _database.CreateContext();
        var result = await Service(read).SeasonGroupsAsync(CancellationToken.None);

        var season = Assert.Single(result.Items);
        Assert.Equal(1, season.SeasonNumber);
        Assert.Equal([B("NTb", 2, [1, 2]), B("FLUX", 1, [3]), B(null, 1, [4])], season.Buckets, BucketComparer.Instance);
    }

    [Fact]
    public async Task A_series_with_a_season_in_hevc_and_another_in_h264_is_listed_with_every_season()
    {
        await using (var db = _database.CreateContext())
        {
            var mixed = await SeriesAsync(db, "Across Show");
            AddFile(db, mixed, 1, [1], "x264", "A");
            AddFile(db, mixed, 1, [2], "h264", "A");
            AddFile(db, mixed, 2, [1], "x265", "B");
            AddFile(db, mixed, 2, [2], "x265", "B");
            AddFile(db, mixed, 2, [3], "x264", "B");
            var same = await SeriesAsync(db, "Same Show");
            AddFile(db, same, 1, [1], "x265", "A");
            AddFile(db, same, 1, [2], "x264", "A");
            AddFile(db, same, 1, [3], "x265", "A");
            AddFile(db, same, 2, [1], "h265", "A");
            await db.SaveChangesAsync();
        }

        await using var read = _database.CreateContext();
        var result = await Service(read).SeriesCodecsAsync(CancellationToken.None);

        var series = Assert.Single(result.Items);
        Assert.Equal("Across Show", series.Series.Title);
        Assert.Equal([1, 2], series.Seasons.Select(s => s.SeasonNumber));
        Assert.Equal([B("h264", 2, [1, 2])], series.Seasons[0].Codecs, BucketComparer.Instance);
        Assert.Equal([B("h265", 2, [1, 2]), B("h264", 1, [3])], series.Seasons[1].Codecs, BucketComparer.Instance);
    }

    [Fact]
    public async Task Codecs_are_compared_and_shown_as_the_media_info_spells_them_with_the_oldest_file_first_when_only_the_case_differs()
    {
        await using (var db = _database.CreateContext())
        {
            var show = await SeriesAsync(db, "Spelling Show");
            AddFile(db, show, 1, [1], "av1", "A");
            await db.SaveChangesAsync();
            AddFile(db, show, 1, [2], "AV1", "A");
            await db.SaveChangesAsync();
            AddFile(db, show, 1, [3], "HEVC", "A");
            AddFile(db, show, 1, [4], "X265", "A");
            AddFile(db, show, 1, [5], "", "A");
            AddFile(db, show, 2, [1], "É", "A");
            AddFile(db, show, 2, [2], "é", "A");
            AddFile(db, show, 2, [3], "é", "A");
            AddFile(db, show, 3, [1], "AVC", "A");
            AddFile(db, show, 3, [2], "x264", "A");
            await db.SaveChangesAsync();
        }

        await using var read = _database.CreateContext();
        var result = await Service(read).SeasonCodecsAsync(CancellationToken.None);

        Assert.Equal([1, 2], result.Items.Select(i => i.SeasonNumber));
        Assert.Equal([B("h265", 2, [3, 4]), B("av1", 1, [1]), B("AV1", 1, [2])], result.Items[0].Buckets, BucketComparer.Instance);
        Assert.Equal([B("é", 2, [2, 3]), B("É", 1, [1])], result.Items[1].Buckets, BucketComparer.Instance);
        Assert.Equal(1, result.FilesWithoutMediaInfo);
    }

    [Fact]
    public async Task Release_groups_differing_by_case_or_surrounding_spaces_are_one_group_shown_in_its_most_common_spelling()
    {
        await using (var db = _database.CreateContext())
        {
            var show = await SeriesAsync(db, "Groups Show");
            AddFile(db, show, 1, [1], "x265", "É");
            AddFile(db, show, 1, [2], "x265", "\té");
            AddFile(db, show, 1, [3], "x265", "é\u00a0");
            AddFile(db, show, 1, [4], "x265", " \t");
            AddFile(db, show, 2, [1], "x265", "é");
            AddFile(db, show, 2, [2], "x265", " É ");
            AddFile(db, show, 2, [3], "x265", "NTb");
            AddFile(db, show, 2, [4], "x265", "é\t");
            AddFile(db, show, 2, [5], "x265", "");
            await db.SaveChangesAsync();
        }

        await using var read = _database.CreateContext();
        var result = await Service(read).SeasonGroupsAsync(CancellationToken.None);

        var season = Assert.Single(result.Items);
        Assert.Equal(2, season.SeasonNumber);
        Assert.Equal([B("é", 3, [1, 2, 4]), B("NTb", 1, [3]), B(null, 1, [5])], season.Buckets, BucketComparer.Instance);
    }

    [Fact]
    public async Task A_series_using_another_order_is_checked_by_its_seasons_and_numbers_without_the_episodes_that_order_lacks()
    {
        await using (var db = _database.CreateContext())
        {
            var show = await SeriesAsync(db, "Order Show");
            show.Series.Ordering = EpisodeOrder.TmdbDefault;
            AddFile(db, show, 1, [1, 2, 3], "x264", "A");
            AddFile(db, show, 1, [4], "x265", "B");
            AddFile(db, show, 1, [5], "x265", "B");
            AddFile(db, show, 0, [1], "x265", "B");
            AddFile(db, show, 0, [2], "AV1", "C");
            AddFile(db, show, 1, [6], null, "C");
            AddFile(db, show, 1, [], null, "C");
            foreach (var episode in db.Episodes.Local)
            {
                (episode.OrderSeasonNumber, episode.OrderEpisodeNumber) = (episode.SeasonNumber, episode.EpisodeNumber) switch
                {
                    (1, 1) => (3, 1),
                    (1, 2) => (2, 9),
                    (1, 3) => (2, 8),
                    (1, 4) => (3, 2),
                    (1, 5) => (2, (int?)null),
                    (0, 1) => (2, 1),
                    (0, 2) => (0, 1),
                    _ => ((int?)null, (int?)null),
                };
            }

            await db.SaveChangesAsync();
        }

        await using var read = _database.CreateContext();
        var codecs = await Service(read).SeasonCodecsAsync(CancellationToken.None);
        var groups = await Service(read).SeasonGroupsAsync(CancellationToken.None);
        var series = await Service(read).SeriesCodecsAsync(CancellationToken.None);

        var season = Assert.Single(codecs.Items);
        Assert.True(season.Series.OrderSeasons);
        Assert.Equal(2, season.SeasonNumber);
        Assert.Equal([B("h264", 1, [8, 9]), B("h265", 1, [1])], season.Buckets, BucketComparer.Instance);
        Assert.Equal(0, codecs.FilesWithoutMediaInfo);
        Assert.Equal([B("A", 1, [8, 9]), B("B", 1, [1])], Assert.Single(groups.Items).Buckets, BucketComparer.Instance);
        Assert.Equal([2, 3], Assert.Single(series.Items).Seasons.Select(s => s.SeasonNumber));
    }

    [Fact]
    public async Task A_file_without_episodes_still_counts_in_its_season()
    {
        await using (var db = _database.CreateContext())
        {
            var show = await SeriesAsync(db, "Orphan Show");
            AddFile(db, show, 1, [1], "x264", "A");
            AddFile(db, show, 1, [], "x265", "B");
            AddFile(db, show, 1, [], null, null);
            await db.SaveChangesAsync();
        }

        await using var read = _database.CreateContext();
        var result = await Service(read).SeasonCodecsAsync(CancellationToken.None);

        Assert.Equal([B("h264", 1, [1]), B("h265", 1, [])], Assert.Single(result.Items).Buckets, BucketComparer.Instance);
        Assert.Equal(1, result.FilesWithoutMediaInfo);
    }

    [Theory]
    [InlineData("season codecs")]
    [InlineData("season groups")]
    [InlineData("series codecs")]
    public async Task A_file_replaced_while_a_check_reads_neither_waits_for_it_nor_shows_without_its_episode(string check)
    {
        await using (var db = _database.CreateContext())
        {
            var show = await SeriesAsync(db, "Busy Show");
            AddFile(db, show, 1, [1], "x264", "A");
            AddFile(db, show, 1, [2], "x265", "B");
            AddFile(db, show, 2, [1], "x265", "B");
            await db.SaveChangesAsync();
        }

        var replace = new BeforeSecondQuery(async () =>
        {
            await using var db = _database.CreateContext();
            var target = await db.EpisodeTargets.Include(t => t.EpisodeFile).SingleAsync(t => t.Episode.SeasonNumber == 1 && t.Episode.EpisodeNumber == 1);
            var old = target.EpisodeFile!;
            target.EpisodeFile = new EpisodeFile { VersionId = old.VersionId, RelativePath = "new.mkv", SeasonNumber = 1, QualityId = old.QualityId, ReleaseGroup = "C", MediaInfo = new MediaInfo { VideoCodec = "AV1" } };
            db.EpisodeFiles.Remove(old);
            await db.SaveChangesAsync();
        });
        string connection;
        await using (var db = _database.CreateContext())
        {
            connection = db.Database.GetConnectionString()!;
        }

        await using var read = new BigarrDbContext(new DbContextOptionsBuilder<BigarrDbContext>().UseSqlite(connection).AddInterceptors(replace).Options);
        Task<List<MediaCheckBucket>> FirstSeasonAsync() => FirstSeasonOfAsync(Service(read), check);

        var during = await FirstSeasonAsync();
        Assert.True(replace.Done);
        var after = await FirstSeasonAsync();

        var (first, second, replaced) = check == "season groups" ? ("A", "B", "C") : ("h264", "h265", "AV1");
        Assert.Equal([B(first, 1, [1]), B(second, 1, [2])], during, BucketComparer.Instance);
        Assert.Equal(new[] { B(replaced, 1, [1]), B(second, 1, [2]) }.OrderBy(b => b.Value, StringComparer.OrdinalIgnoreCase), after, BucketComparer.Instance);
    }

    private static async Task<List<MediaCheckBucket>> FirstSeasonOfAsync(MediaChecksService service, string check) => check switch
    {
        "season codecs" => Assert.Single((await service.SeasonCodecsAsync(CancellationToken.None)).Items).Buckets,
        "season groups" => Assert.Single((await service.SeasonGroupsAsync(CancellationToken.None)).Items).Buckets,
        _ => Assert.Single((await service.SeriesCodecsAsync(CancellationToken.None)).Items).Seasons[0].Codecs,
    };

    [Fact]
    public async Task A_season_missing_an_episode_between_two_it_has_is_listed_but_not_one_missing_at_the_start_or_the_end()
    {
        await using (var db = _database.CreateContext())
        {
            var show = await SeriesAsync(db, "Gap Show");
            AddFile(db, show, 1, [1], "x265", "A");
            AddFile(db, show, 1, [2, 3], "x265", "A");
            AddEpisode(db, show, 1, 4, monitored: true);
            AddFile(db, show, 1, [5], "x265", "A");
            AddEpisode(db, show, 1, 6, monitored: false);
            AddFile(db, show, 1, [7], "x265", "A");
            AddEpisode(db, show, 1, 8, monitored: true);
            AddEpisode(db, show, 2, 1, monitored: true);
            AddFile(db, show, 2, [2], "x265", "A");
            AddFile(db, show, 2, [3], "x265", "A");
            AddEpisode(db, show, 2, 4, monitored: true);
            AddFile(db, show, 0, [1], "x265", "A");
            AddEpisode(db, show, 0, 2, monitored: true);
            AddFile(db, show, 0, [3], "x265", "A");
            var whole = await SeriesAsync(db, "Whole Show");
            AddFile(db, whole, 1, [1], "x265", "A");
            AddFile(db, whole, 1, [2], "x265", "A");
            await db.SaveChangesAsync();
        }

        await using var read = _database.CreateContext();
        var result = await Service(read).SeasonGapsAsync(CancellationToken.None);

        var season = Assert.Single(result.Items);
        Assert.Equal("Gap Show", season.Series.Title);
        Assert.Equal(1, season.SeasonNumber);
        Assert.Equal([(4, true), (6, false)], season.Missing.Select(m => (m.EpisodeNumber, m.Monitored)));
        Assert.Equal([1, 2, 3, 5, 7], season.Present);
    }

    [Fact]
    public async Task Recent_popular_films_in_h264_are_listed_the_most_voted_first()
    {
        await using (var db = _database.CreateContext())
        {
            await FilmAsync(db, 1, "Popular Recent", 2024, votes: 5000, "x264");
            await FilmAsync(db, 2, "More Popular", 2022, votes: 20000, "h264");
            await FilmAsync(db, 3, "Already HEVC", 2024, votes: 20000, "x265");
            await FilmAsync(db, 4, "Too Old", 2010, votes: 30000, "x264");
            await FilmAsync(db, 5, "Obscure", 2024, votes: 120, "x264");
            await FilmAsync(db, 6, "No Media Info", 2024, votes: 9000, null);
        }

        await using var read = _database.CreateContext();
        var result = await Service(read).PopularH264Async(minVotes: 1000, years: 10, CancellationToken.None);

        Assert.Equal(["More Popular", "Popular Recent"], result.Items.Select(i => i.Title));
        Assert.Equal(2016, result.SinceYear);
        Assert.Equal("h264", result.Items[0].Codec);
        Assert.Equal(20000, result.Items[0].TmdbVotes);

        var wider = await Service(read).PopularH264Async(minVotes: 100, years: 20, CancellationToken.None);
        Assert.Equal(["Too Old", "More Popular", "Popular Recent", "Obscure"], wider.Items.Select(i => i.Title));
    }

    private static MediaChecksService Service(BigarrDbContext db) => new(db, new MutableTimeProvider(Now));

    private async Task<SeriesVersion> SeriesAsync(BigarrDbContext db, string title)
    {
        var root = db.RootFolders.Local.FirstOrDefault() ?? db.RootFolders.Add(new RootFolder { Path = "/data/tv", Kind = MediaKind.Series }).Entity;
        var profile = db.QualityProfiles.Local.FirstOrDefault() ?? db.QualityProfiles.Add(new QualityProfile { Name = "1080p", PreferredLanguage = "en", Cutoff = TestData.BlurayQualityId }).Entity;
        if (db.QualityDefinitions.Local.Count == 0 && !db.QualityDefinitions.Any())
        {
            db.QualityDefinitions.Add(new QualityDefinition { Id = TestData.BlurayQualityId, Name = "Bluray-1080p", Source = QualitySource.Bluray, Resolution = 1080 });
        }

        var series = new Bigarr.Domain.Tv.Series { TvdbId = _nextTvdb++, Title = title, SortTitle = title.ToLowerInvariant(), DefaultRootFolder = root };
        var version = new SeriesVersion { Series = series, Name = "1080p", IsDefault = true, QualityProfile = profile, RootFolder = root, FolderName = title };
        db.Series.Add(series);
        db.SeriesVersions.Add(version);
        await db.SaveChangesAsync();
        return version;
    }

    private void AddFile(BigarrDbContext db, SeriesVersion version, int seasonNumber, int[] episodes, string? codec, string? group)
    {
        var series = version.Series;
        var season = db.Seasons.Local.FirstOrDefault(s => s.Series == series && s.SeasonNumber == seasonNumber)
                     ?? db.Seasons.Add(new Season { Series = series, SeasonNumber = seasonNumber }).Entity;
        var file = new EpisodeFile
        {
            Version = version,
            RelativePath = $"Season {seasonNumber}/{series.Title}.S{seasonNumber:00}{(episodes.Length == 0 ? $".{_nextTvdb++}" : $"E{episodes[0]:00}")}.mkv",
            SeasonNumber = seasonNumber,
            Size = 1,
            QualityId = TestData.BlurayQualityId,
            ReleaseGroup = group,
            MediaInfo = codec is null ? null : new MediaInfo { VideoCodec = codec },
        };
        db.EpisodeFiles.Add(file);
        foreach (var number in episodes)
        {
            var episode = new Episode { Series = series, Season = season, TvdbId = _nextTvdb++, SeasonNumber = seasonNumber, EpisodeNumber = number, Title = $"E{number}" };
            db.Episodes.Add(episode);
            db.EpisodeTargets.Add(new EpisodeTarget { Version = version, Episode = episode, EpisodeFile = file });
        }
    }

    private void AddEpisode(BigarrDbContext db, SeriesVersion version, int seasonNumber, int number, bool monitored)
    {
        var series = version.Series;
        var season = db.Seasons.Local.FirstOrDefault(s => s.Series == series && s.SeasonNumber == seasonNumber)
                     ?? db.Seasons.Add(new Season { Series = series, SeasonNumber = seasonNumber }).Entity;
        var episode = new Episode { Series = series, Season = season, TvdbId = _nextTvdb++, SeasonNumber = seasonNumber, EpisodeNumber = number, Title = $"E{number}" };
        db.Episodes.Add(episode);
        db.EpisodeTargets.Add(new EpisodeTarget { Version = version, Episode = episode, Monitored = monitored });
    }

    private static async Task FilmAsync(BigarrDbContext db, int tmdbId, string title, int year, int votes, string? codec)
    {
        var (movie, version) = await TestData.SeedMovieAsync(db, tmdbId);
        movie.Title = title;
        movie.SortTitle = title.ToLowerInvariant();
        movie.Year = year;
        movie.Ratings = new MovieRatings { Tmdb = new RatingValue(7.5, votes) };
        var file = TestData.NewFile(version, $"{title}.mkv");
        file.MediaInfo = codec is null ? null : new MediaInfo { VideoCodec = codec };
        db.MediaFiles.Add(file);
        await db.SaveChangesAsync();
    }

    /// <summary>A bucket to compare with: the comparer checks the ids only by their count, one per episode.</summary>
    private static MediaCheckBucket B(string? value, int files, int[] episodes) => new(value, files, [.. episodes], []);

    /// <summary>Runs a write once, between the first query of a check and its second.</summary>
    private sealed class BeforeSecondQuery(Func<Task> write) : DbCommandInterceptor
    {
        private int _queries;

        public bool Done { get; private set; }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (++_queries == 2)
            {
                await write();
                Done = true;
            }

            return result;
        }
    }

    private sealed class BucketComparer : IEqualityComparer<MediaCheckBucket>
    {
        public static readonly BucketComparer Instance = new();

        public bool Equals(MediaCheckBucket? x, MediaCheckBucket? y) =>
            x is not null && y is not null && x.Value == y.Value && x.Files == y.Files && x.Episodes.SequenceEqual(y.Episodes) && IdsFit(x) && IdsFit(y);

        private static bool IdsFit(MediaCheckBucket b) => b.EpisodeIds.Count == 0 || b.EpisodeIds.Count == b.Episodes.Count;

        public int GetHashCode(MediaCheckBucket obj) => HashCode.Combine(obj.Value, obj.Files);
    }
}
