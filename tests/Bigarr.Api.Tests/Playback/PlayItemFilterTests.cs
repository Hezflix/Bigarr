using Bigarr.Api.Features.Playback;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Api.Tests.Persistence;
using Bigarr.Domain.MediaServers;
using Bigarr.Domain.Playback;
using Microsoft.EntityFrameworkCore;

namespace Bigarr.Api.Tests.Playback;

/// <summary>The two filters that look at the played item, an episode's plays and the films not linked: what they keep, and that they read the items first.</summary>
public sealed class PlayItemFilterTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 3, 14, 20, 0, 0, DateTimeKind.Utc);
    private static readonly EpisodeMatch Wanted = new(TvdbId: 501, ShowTvdbId: 11, ShowTmdbId: 22, ShowImdbId: "tt33", SeasonNumber: 2, EpisodeNumber: 5);

    private readonly SqliteTestDatabase _database = new();

    [Fact]
    public async Task An_episode_is_found_by_any_of_its_ids_on_every_item_that_is_it()
    {
        await using var db = _database.CreateContext();
        var (server, alice, bob) = await SeedAsync(db);
        var byOwnId = Play(alice, Episode(server, "own", 9, 9, tvdbId: 501), 1);
        var byShowTvdb = Play(alice, Episode(server, "tvdb", 2, 5, showTvdbId: 11), 2);
        var byShowTmdb = Play(bob, Episode(server, "tmdb", 2, 5, showTmdbId: 22), 3);
        var byShowImdb = Play(bob, Episode(server, "imdb", 2, 5, showImdbId: "tt33"), 40);
        var others = new[]
        {
            Play(alice, Episode(server, "next", 2, 6, showTvdbId: 11), 1),
            Play(alice, Episode(server, "season", 3, 5, showTvdbId: 11), 1),
            Play(alice, Episode(server, "show", 2, 5, showTvdbId: 12), 1),
            Play(alice, Episode(server, "no ids", 2, 5), 1),
            Play(alice, new MediaServerItem { MediaServerId = server.Id, RatingKey = "film", Kind = MediaItemKind.Movie, Title = "A film with the same number", TvdbId = 501 }, 1),
        };
        db.Plays.AddRange([byOwnId, byShowTvdb, byShowTmdb, byShowImdb, .. others]);
        await db.SaveChangesAsync();

        Assert.Equal([byOwnId.Id, byShowTvdb.Id, byShowTmdb.Id, byShowImdb.Id], await IdsAsync(db, new PlayFilter(Episode: Wanted)));
        Assert.Equal([byShowTmdb.Id, byShowImdb.Id], await IdsAsync(db, new PlayFilter(UserId: bob.Id, Episode: Wanted)));
        Assert.Equal([byShowTmdb.Id], await IdsAsync(db, new PlayFilter(UserId: bob.Id, From: Now.AddDays(-30), Episode: Wanted)));
        Assert.Empty(await IdsAsync(db, new PlayFilter(Kind: MediaItemKind.Movie, Episode: Wanted)));

        // An id Bigarr does not know matches no item that lacks it too.
        Assert.Empty(await IdsAsync(db, new PlayFilter(Episode: new EpisodeMatch(null, null, null, null, 2, 5))));
    }

    [Fact]
    public async Task A_film_play_is_not_linked_when_neither_the_play_nor_its_item_is()
    {
        await using var db = _database.CreateContext();
        var (server, alice, bob) = await SeedAsync(db);
        var (movie, _) = await TestData.SeedMovieAsync(db);
        MediaServerItem Film(string key, int? movieId = null) => new() { MediaServerId = server.Id, RatingKey = key, Kind = MediaItemKind.Movie, Title = key, MovieId = movieId };
        var unknown = Film("unknown");
        var first = Play(alice, unknown, 1);
        var second = Play(bob, unknown, 2);
        var linkedPlay = Play(alice, unknown, 3);
        linkedPlay.MovieId = movie.Id;
        db.Plays.AddRange(first, second, linkedPlay, Play(alice, Film("linked item", movie.Id), 4), Play(alice, Episode(server, "episode", 1, 1), 5));
        await db.SaveChangesAsync();

        Assert.Equal([first.Id, second.Id], await IdsAsync(db, new PlayFilter(Unmatched: true)));
        Assert.Equal([second.Id], await IdsAsync(db, new PlayFilter(UserId: bob.Id, Unmatched: true)));
        Assert.Empty(await IdsAsync(db, new PlayFilter(MovieId: movie.Id, Unmatched: true)));
        Assert.Empty(await IdsAsync(db, new PlayFilter(Kind: MediaItemKind.Episode, Unmatched: true)));
    }

    /// <summary>Tested on the play's side, or with a plain "MovieId is null", SQLite reads every play, or every episode play.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_plays_are_read_from_the_items_that_match(bool unmatched)
    {
        await using var db = _database.CreateContext();
        var filter = unmatched ? new PlayFilter(Unmatched: true) : new PlayFilter(Episode: Wanted);
        await using var command = Filter(db, filter).CreateDbCommand();
        command.CommandText = "EXPLAIN QUERY PLAN " + command.CommandText;
        await db.Database.OpenConnectionAsync();

        var plan = new List<string>();
        await using (var reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                plan.Add(reader.GetString(3));
            }
        }

        Assert.Contains(plan, step => step.Contains("IX_Plays_ItemId_UserId (ItemId=?)", StringComparison.Ordinal));
    }

    public void Dispose() => _database.Dispose();

    private static IQueryable<Play> Filter(BigarrDbContext db, PlayFilter filter) =>
        PlaybackService.Filter(db.Plays.AsNoTracking(), db.PlayStreams.AsNoTracking(), db.MediaServerItems.AsNoTracking(), filter);

    private static Task<List<int>> IdsAsync(BigarrDbContext db, PlayFilter filter) =>
        Filter(db, filter).OrderByDescending(p => p.StartedAt).Select(p => p.Id).ToListAsync();

    private static async Task<(MediaServer Server, MediaServerUser Alice, MediaServerUser Bob)> SeedAsync(BigarrDbContext db)
    {
        var server = db.MediaServers.Add(new MediaServer { Name = "Plex", Url = "http://127.0.0.1:9", Token = "t" }).Entity;
        await db.SaveChangesAsync();
        var alice = db.MediaServerUsers.Add(new MediaServerUser { MediaServerId = server.Id, ExternalId = "1", Name = "alice", FirstSeenAt = Now, LastSeenAt = Now }).Entity;
        var bob = db.MediaServerUsers.Add(new MediaServerUser { MediaServerId = server.Id, ExternalId = "2", Name = "bob", FirstSeenAt = Now, LastSeenAt = Now }).Entity;
        await db.SaveChangesAsync();
        return (server, alice, bob);
    }

    private static MediaServerItem Episode(MediaServer server, string key, int season, int episode, int? tvdbId = null, int? showTvdbId = null, int? showTmdbId = null, string? showImdbId = null) => new()
    {
        MediaServerId = server.Id,
        RatingKey = key,
        Kind = MediaItemKind.Episode,
        Title = key,
        TvdbId = tvdbId,
        ShowTvdbId = showTvdbId,
        ShowTmdbId = showTmdbId,
        ShowImdbId = showImdbId,
        SeasonNumber = season,
        EpisodeNumber = episode,
    };

    private static Play Play(MediaServerUser user, MediaServerItem item, int daysAgo) => new()
    {
        User = user,
        Item = item,
        StartedAt = Now.AddDays(-daysAgo),
        StoppedAt = Now.AddDays(-daysAgo).AddMinutes(40),
        PlayedSeconds = 2400,
    };
}
