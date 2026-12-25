namespace Bigarr.Api.Tests.Blocklist;

using Bigarr.Api.Features.Blocklist;
using Bigarr.Api.Tests.Persistence;
using Bigarr.Domain.Acquisition;
using Bigarr.Domain.Library;
using Bigarr.Domain.Movies;
using Bigarr.Domain.Tv;
using Microsoft.EntityFrameworkCore;

/// <summary>
/// The blocklist is paged before its films, shows and episodes are read: pages, order, totals and each entry's names must
/// be what the whole list, sorted in memory, gives.
/// </summary>
public sealed class BlocklistPageTests : IDisposable
{
    private static readonly DateTime Origin = new(2026, 3, 1, 12, 0, 0, DateTimeKind.Utc);

    private readonly SqliteTestDatabase _database = new();

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task Pages_mix_films_and_episodes_newest_first_with_equal_dates_by_id()
    {
        var (first, second, episode) = await SeedAsync();
        int[] targets = [first.Id, episode.Id, second.Id, first.Id, episode.Id];
        List<BlocklistEntry> all;
        await using (var db = _database.CreateContext())
        {
            // Every third entry shares the date of the one before it.
            db.Blocklist.AddRange(Enumerable.Range(0, 23).Select(i => Entry(targets[i % targets.Length], i, Origin.AddMinutes(i - (i % 3 == 2 ? 1 : 0)))));
            await db.SaveChangesAsync();
            all = [.. (await db.Blocklist.AsNoTracking().ToListAsync()).OrderByDescending(e => e.CreatedAt).ThenByDescending(e => e.Id)];
        }

        async Task CheckAsync(int? movieId, int? seriesId, Func<BlocklistEntry, bool> matches)
        {
            var expected = all.Where(matches).ToList();
            foreach (var pageSize in new[] { 1, 4, 200 })
            {
                // Through the short last page and one past the end.
                for (var page = 1; page <= (expected.Count / pageSize) + 2; page++)
                {
                    await using var db = _database.CreateContext();
                    var actual = await new BlocklistService(db).ListAsync(movieId, page, pageSize, CancellationToken.None, seriesId);
                    Assert.Equal(expected.Count, actual.Total);
                    Assert.Equal(expected.Skip((page - 1) * pageSize).Take(pageSize).Select(e => e.Id), actual.Items.Select(e => e.Id));
                    Assert.All(actual.Items, item =>
                    {
                        if (item.VersionId == episode.Id)
                        {
                            Assert.Equal(("HD", "Breaking Bad", "S01E02", "https://img/show.jpg"), (item.VersionName, item.SeriesTitle, item.Episode, item.PosterUrl));
                            Assert.Equal(episode.Version.SeriesId, item.SeriesId);
                            Assert.Null(item.MovieId);
                            Assert.Null(item.MovieTitle);
                        }
                        else
                        {
                            var version = item.VersionId == first.Id ? first : second;
                            Assert.Equal((version.Name, version.Movie.Title, version.Movie.Year), (item.VersionName, item.MovieTitle, item.MovieYear));
                            Assert.Equal(version.MovieId, item.MovieId);
                            Assert.Equal($"https://img/{version.Movie.TmdbId}.jpg", item.PosterUrl);
                            Assert.Null(item.SeriesId);
                            Assert.Null(item.Episode);
                        }
                    });
                }
            }
        }

        await CheckAsync(null, null, _ => true);
        await CheckAsync(first.MovieId, null, e => e.TargetId == first.Id);
        await CheckAsync(null, episode.Version.SeriesId, e => e.TargetId == episode.Id);
        await CheckAsync(first.MovieId, episode.Version.SeriesId, _ => false);
        await CheckAsync(999, null, _ => false);
    }

    [Fact]
    public async Task An_entry_whose_target_is_gone_is_listed_without_a_title()
    {
        var (first, _, _) = await SeedAsync();
        await using var db = _database.CreateContext();
        await db.Database.OpenConnectionAsync();
        await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys=OFF");
        db.Blocklist.AddRange(Entry(first.Id, 1, Origin), Entry(9999, 2, Origin));
        await db.SaveChangesAsync();

        var page = await new BlocklistService(db).ListAsync(null, 1, 50, CancellationToken.None);

        Assert.Equal(2, page.Total);
        Assert.Equal([9999, first.Id], page.Items.Select(e => e.VersionId));
        Assert.Null(page.Items[0].VersionName);
        Assert.Null(page.Items[0].MovieId);
        Assert.Null(page.Items[0].SeriesId);
        Assert.Equal(first.Name, page.Items[1].VersionName);
    }

    [Fact]
    public async Task An_empty_blocklist_is_an_empty_page()
    {
        await using var db = _database.CreateContext();

        var page = await new BlocklistService(db).ListAsync(null, 1, 50, CancellationToken.None);

        Assert.Empty(page.Items);
        Assert.Equal(0, page.Total);
    }

    private static BlocklistEntry Entry(int targetId, int number, DateTime at) => new()
    {
        TargetId = targetId,
        ReleaseGuid = $"guid-{number}",
        SourceTitle = $"Release.{number}.1080p.WEB-DL-GRP",
        CreatedAt = at,
    };

    private async Task<(MovieVersion First, MovieVersion Second, EpisodeTarget Episode)> SeedAsync()
    {
        await using var db = _database.CreateContext();
        var (_, first) = await TestData.SeedMovieAsync(db, 603);
        var (inception, second) = await TestData.SeedMovieAsync(db, 27205, "4k");
        inception.Title = "Inception";
        inception.Year = 2010;
        foreach (var movie in new[] { first.Movie, inception })
        {
            movie.Images = [new MediaImage(ImageType.Fanart, "https://img/fanart.jpg"), new MediaImage(ImageType.Poster, $"https://img/{movie.TmdbId}.jpg")];
        }

        var root = db.RootFolders.Add(new RootFolder { Path = "/data/tv", Kind = MediaKind.Series }).Entity;
        var series = new Series
        {
            TvdbId = 81189,
            Title = "Breaking Bad",
            SortTitle = "breaking bad",
            Year = 2008,
            DefaultRootFolder = root,
            Images = [new MediaImage(ImageType.Poster, "https://img/show.jpg")],
        };
        var season = new Season { Series = series, SeasonNumber = 1 };
        var version = new SeriesVersion { Series = series, Name = "HD", IsDefault = true, QualityProfileId = first.QualityProfileId, RootFolder = root, FolderName = "Breaking Bad (2008)" };
        var episode = new EpisodeTarget
        {
            Version = version,
            Episode = new Episode { Series = series, Season = season, TvdbId = 349235, SeasonNumber = 1, EpisodeNumber = 2, Title = "Cat's in the Bag..." },
        };
        db.EpisodeTargets.Add(episode);
        await db.SaveChangesAsync();
        return (first, second, episode);
    }
}
