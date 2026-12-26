using Bigarr.Api.Features.Movies;
using Bigarr.Api.Features.Search;
using Bigarr.Api.Infrastructure.Events;
using Bigarr.Api.Infrastructure.Files;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Api.Tests.Persistence;
using Bigarr.Domain.Acquisition;
using Bigarr.Domain.Events;
using Bigarr.Domain.History;
using Bigarr.Domain.MediaServers;
using Bigarr.Domain.Movies;
using Bigarr.Domain.Playback;
using Bigarr.Domain.Tags;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;

namespace Bigarr.Api.Tests.Movies;

/// <summary>Films deleted several per save when their files stay: the same rows, events and answers as one by one, whatever fails.</summary>
public sealed class BulkDeleteGroupTests : IDisposable
{
    private readonly SqliteTestDatabase _database = new();

    public void Dispose() => _database.Dispose();

    [Theory]
    [InlineData("all", true, 2)]
    [InlineData("all", false, 2)]
    [InlineData("default", true, 10)]
    [InlineData("version:1080p", false, 10)]
    public async Task A_group_leaves_the_same_database_and_answer_as_film_by_film(string versions, bool exclude, int saves)
    {
        using var other = new SqliteTestDatabase();
        var ids = await SeedAsync(_database, 6);
        Assert.Equal(ids, await SeedAsync(other, 6));
        // Out of order, one id twice, one unknown between the films.
        List<int> asked = [ids[4], ids[0], ids[0], ids[1], ids[3], 9999, ids[2]];

        var counter = new Saves();
        var together = await DeleteAsync(_database, asked, versions, exclude, counter);
        var alone = new List<BulkMovieResult>();
        foreach (var id in asked.Distinct())
        {
            alone.AddRange((await DeleteAsync(other, [id], versions, exclude)).Results);
        }

        Assert.Equal(alone.Select(Describe), together.Results.Select(Describe));
        Assert.Equal(await DumpAsync(other), await DumpAsync(_database));
        Assert.Equal(saves, counter.Count);
        Assert.Contains(together.Results, r => r.Outcome == BulkOutcome.MovieDeleted);
        await using var db = _database.CreateContext();
        Assert.True(await db.Movies.AnyAsync(m => m.Id == ids[5]));
        Assert.Equal(exclude, await db.MovieExclusions.AnyAsync(e => e.TmdbId == 1003));
    }

    [Fact]
    public async Task A_group_that_fails_to_save_goes_film_by_film()
    {
        var ids = await SeedAsync(_database, 4);
        var saves = new Saves { Before = (_, films) => films > 1 ? throw new DbUpdateException("no groups today") : null };

        var response = await DeleteAsync(_database, ids, "all", exclude: true, saves);

        Assert.All(response.Results, r => Assert.Equal(BulkOutcome.MovieDeleted, r.Outcome));
        // The group is tried once, not again for each film of it.
        Assert.Equal(5, saves.Count);
        await using var db = _database.CreateContext();
        Assert.Equal(0, await db.Movies.CountAsync() + await db.MovieVersions.CountAsync() + await db.MediaFiles.CountAsync());
        Assert.Equal(4, await db.Outbox.CountAsync());
        Assert.Equal(4, await db.MovieExclusions.CountAsync());
    }

    [Fact]
    public async Task A_film_the_database_refuses_to_delete_stays_whole_and_stops_there_like_film_by_film()
    {
        var ids = await SeedAsync(_database, 4);
        await using (var db = _database.CreateContext())
        {
            // Fires on the last row of the film to go, once its versions and files are already out.
            await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER Refuse BEFORE DELETE ON Movies WHEN OLD.TmdbId = 1002 BEGIN SELECT RAISE(ABORT, 'refused'); END");
        }

        await Assert.ThrowsAsync<DbUpdateException>(() => DeleteAsync(_database, ids, "all", exclude: true));

        await using var after = _database.CreateContext();
        Assert.Equal([ids[2], ids[3]], await after.Movies.OrderBy(m => m.Id).Select(m => m.Id).ToListAsync());
        var refused = await after.Movies.Include(m => m.Versions).ThenInclude(v => v.File).SingleAsync(m => m.Id == ids[2]);
        Assert.Equal(2, refused.Versions.Count);
        Assert.NotNull(refused.Versions.Single(v => v.IsDefault).File);
        Assert.Equal(2, await after.Outbox.CountAsync());
        Assert.Equal([1000, 1001], await after.MovieExclusions.OrderBy(e => e.TmdbId).Select(e => e.TmdbId).ToListAsync());
    }

    [Fact]
    public async Task A_film_deleted_meanwhile_is_reported_and_the_others_of_its_group_go()
    {
        var ids = await SeedAsync(_database, 3);
        // The plan is read, then the film goes before the group is loaded.
        var gone = new BeforeGraph(() =>
        {
            using var db = _database.CreateContext();
            db.Movies.Where(m => m.Id == ids[1]).ExecuteDelete();
        });

        var response = await DeleteAsync(_database, ids, "all", exclude: false, gone);

        Assert.Equal([BulkOutcome.MovieDeleted, BulkOutcome.Failed, BulkOutcome.MovieDeleted], response.Results.Select(r => r.Outcome));
        await using var after = _database.CreateContext();
        Assert.Equal(0, await after.Movies.CountAsync());
        Assert.Equal(2, await after.Outbox.CountAsync());
    }

    [Fact]
    public async Task A_version_added_meanwhile_keeps_its_film()
    {
        var ids = await SeedAsync(_database, 6);
        // These two have one version only.
        List<int> asked = [ids[1], ids[3]];
        var added = new BeforeGraph(() =>
        {
            using var db = _database.CreateContext();
            db.MovieVersions.Add(TestData.NewVersion(db.Movies.Include(m => m.Versions).Single(m => m.Id == ids[3]), "4k"));
            db.SaveChanges();
        });

        var response = await DeleteAsync(_database, asked, "version:1080p", exclude: false, added);

        // Its default version cannot go without a successor, which the plan did not name.
        Assert.Equal([BulkOutcome.MovieDeleted, BulkOutcome.Failed], response.Results.Select(r => r.Outcome));
        await using var after = _database.CreateContext();
        Assert.Equal(2, await after.MovieVersions.CountAsync(v => v.MovieId == ids[3]));
        Assert.False(await after.Movies.AnyAsync(m => m.Id == ids[1]));
    }

    [Theory]
    // Nothing the delete relies on: the group goes, and the database settles the new row as it does for one film.
    [InlineData("grab", true)]
    [InlineData("play", true)]
    [InlineData("edit", true)]
    // The film is not what was loaded any more: the group steps back and each film is loaded again.
    [InlineData("version", false)]
    [InlineData("file", false)]
    [InlineData("upgrade", false)]
    [InlineData("file gone", false)]
    [InlineData("deleted", false)]
    [InlineData("exclusion", false)]
    public async Task What_changes_between_the_load_and_the_delete_ends_as_film_by_film(string change, bool together)
    {
        using var other = new SqliteTestDatabase();
        var ids = await SeedAsync(_database, 5);
        Assert.Equal(ids, await SeedAsync(other, 5));
        // The first film: its default version has a file, its 4k one has none.
        var alone = new List<BulkMovieResult>();
        foreach (var id in ids)
        {
            // For a change the group steps back from, film by film sees it before its load.
            IInterceptor? meanwhile = id != ids[0] ? null : together ? new BeforeLock(() => Change(other, change, id)) : new BeforeGraph(() => Change(other, change, id));
            alone.AddRange((await DeleteAsync(other, [id], "all", exclude: true, meanwhile)).Results);
        }

        var gate = new BeforeLock(() => Change(_database, change, ids[0]));
        var response = await DeleteAsync(_database, ids, "all", exclude: true, gate);

        Assert.Equal(alone.Select(Describe), response.Results.Select(Describe));
        Assert.Equal(await DumpAsync(other), await DumpAsync(_database));
        Assert.Equal(together ? 1 : change == "deleted" ? 5 : 6, gate.Count);
    }

    [Fact]
    public async Task A_version_added_between_the_load_and_the_delete_keeps_its_film()
    {
        var ids = await SeedAsync(_database, 6);
        List<int> asked = [ids[1], ids[3]];

        var response = await DeleteAsync(_database, asked, "version:1080p", exclude: false, new BeforeLock(() => Change(_database, "version", ids[3])));

        Assert.Equal([BulkOutcome.MovieDeleted, BulkOutcome.Failed], response.Results.Select(r => r.Outcome));
        await using var after = _database.CreateContext();
        Assert.Equal(2, await after.MovieVersions.CountAsync(v => v.MovieId == ids[3]));
        Assert.Equal(1, await after.MediaFiles.CountAsync(f => f.Version.MovieId == ids[3]));
    }

    [Fact]
    public async Task A_write_lock_held_too_long_ends_the_request_like_film_by_film_with_every_film_whole()
    {
        var ids = await SeedAsync(_database, BulkEditService.FilmsPerSave + 4);
        await using var job = _database.CreateContext();
        await job.Database.OpenConnectionAsync();
        var gate = new BeforeLock(() => job.Database.ExecuteSqlRaw("BEGIN IMMEDIATE"), at: 2) { LockTimeout = 1 };

        var locked = await Assert.ThrowsAsync<SqliteException>(() => DeleteAsync(_database, ids, "all", exclude: false, gate));

        Assert.Equal(5, locked.SqliteErrorCode);
        // Not tried again film by film: each would wait as long again.
        Assert.Equal(2, gate.Count);
        await job.Database.ExecuteSqlRawAsync("ROLLBACK");
        await using var after = _database.CreateContext();
        Assert.Equal(ids.Skip(BulkEditService.FilmsPerSave), await after.Movies.OrderBy(m => m.Id).Select(m => m.Id).ToListAsync());
        Assert.Equal(4, await after.MediaFiles.CountAsync());
        Assert.Equal(BulkEditService.FilmsPerSave, await after.Outbox.CountAsync());
    }

    [Fact]
    public async Task A_cancelled_request_keeps_the_groups_already_saved_and_leaves_the_rest_whole()
    {
        var ids = await SeedAsync(_database, BulkEditService.FilmsPerSave + 5);
        using var cancel = new CancellationTokenSource();
        var saves = new Saves
        {
            Before = (count, _) =>
            {
                if (count == 2)
                {
                    cancel.Cancel();
                }

                return null;
            },
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => DeleteAsync(_database, ids, "all", exclude: false, saves, cancel.Token));

        // Not retried film by film: nobody waits for the answer any more.
        Assert.Equal(2, saves.Count);
        await using var db = _database.CreateContext();
        Assert.Equal(ids.Skip(BulkEditService.FilmsPerSave), await db.Movies.OrderBy(m => m.Id).Select(m => m.Id).ToListAsync());
        Assert.Equal(BulkEditService.FilmsPerSave, await db.Outbox.CountAsync());
        Assert.Equal(5 + ids.Skip(BulkEditService.FilmsPerSave).Count(id => ids.IndexOf(id) % 2 == 0), await db.MovieVersions.CountAsync());
        Assert.Equal(5, await db.MediaFiles.CountAsync());
    }

    /// <summary>What another part of the app may do to a film meanwhile.</summary>
    private static void Change(SqliteTestDatabase database, string change, int movieId)
    {
        using var db = database.CreateContext();
        var movie = db.Movies.Include(m => m.Versions).ThenInclude(v => v.File).Single(m => m.Id == movieId);
        var version = movie.Versions.Single(v => v.IsDefault);
        switch (change)
        {
            case "grab":
                var grab = TestData.NewGrab("Started.Meanwhile");
                grab.DownloadId = "meanwhile";
                grab.Targets.Add(new GrabTarget { TargetId = movie.Versions.Single(v => !v.IsDefault).Id, Active = true });
                db.Grabs.Add(grab);
                break;
            case "play":
                var server = new MediaServer { Name = "Plex", Url = "http://localhost:1", Token = "t" };
                var item = new MediaServerItem { MediaServer = server, RatingKey = "1", Kind = MediaItemKind.Movie, Title = "Film", MovieId = movieId, LinkedVersionId = version.Id };
                db.Plays.Add(new Play { User = new MediaServerUser { MediaServer = server, ExternalId = "1", Name = "alice" }, Item = item, MovieId = movieId, VersionId = version.Id });
                break;
            case "edit":
                movie.Title = "Edited meanwhile";
                version.Monitored = !version.Monitored;
                break;
            case "version":
                db.MovieVersions.Add(TestData.NewVersion(movie, "imax"));
                break;
            case "file":
                db.MediaFiles.Add(TestData.NewFile(movie.Versions.Single(v => !v.IsDefault), "imported.mkv"));
                break;
            case "upgrade":
                db.MediaFiles.Remove(version.File!);
                db.SaveChanges();
                db.MediaFiles.Add(TestData.NewFile(version, "better.mkv"));
                break;
            case "file gone":
                db.MediaFiles.Remove(version.File!);
                break;
            case "deleted":
                db.Movies.Remove(movie);
                break;
            case "exclusion":
                db.MovieExclusions.Add(new MovieExclusion { TmdbId = movie.TmdbId, Title = "Excluded meanwhile" });
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(change));
        }

        db.SaveChanges();
    }

    private static async Task<BulkDeleteResponse> DeleteAsync(SqliteTestDatabase database, List<int> ids, string versions, bool exclude, IInterceptor? interceptor = null, CancellationToken ct = default)
    {
        await using var db = interceptor is null ? database.CreateContext() : database.CreateContext(interceptor);
        var outbox = new OutboxWriter(db, TimeProvider.System);
        var movies = new MovieService(db, null!, new RecycleBin(TimeProvider.System, NullLogger<RecycleBin>.Instance), outbox, new SearchQueue(), TimeProvider.System, NullLogger<MovieService>.Instance);
        var service = new BulkEditService(db, movies, outbox, new SearchQueue(), NullLogger<BulkEditService>.Instance);
        return (await service.DeleteAsync(new BulkDeleteRequest(ids, versions, AddImportExclusion: exclude), ct)).Value!;
    }

    /// <summary>Films with a file, a tag, a history line and an active download; every other one has a second version. The second is excluded already.</summary>
    private static async Task<List<int>> SeedAsync(SqliteTestDatabase database, int count)
    {
        await using var db = database.CreateContext();
        var tag = new Tag { Label = "kids" };
        var ids = new List<int>();
        for (var i = 0; i < count; i++)
        {
            var (movie, version) = await TestData.SeedMovieAsync(db, 1000 + i);
            version.Tags.Add(tag);
            movie.Tags.Add(tag);
            var file = TestData.NewFile(version, $"film-{i}.mkv");
            db.MediaFiles.Add(file);
            if (i % 2 == 0)
            {
                db.MovieVersions.Add(TestData.NewVersion(movie, "4k"));
            }

            var grab = TestData.NewGrab($"Film.{i}");
            grab.DownloadId = $"download-{i}";
            grab.Targets.Add(new GrabTarget { TargetId = version.Id, Active = true });
            db.Grabs.Add(grab);
            db.History.Add(new HistoryEvent { TargetId = version.Id, MovieId = movie.Id, MediaFile = file, TmdbId = movie.TmdbId, MovieTitle = movie.Title, EventType = HistoryEventType.Imported });
            ids.Add(movie.Id);
        }

        db.MovieExclusions.Add(new MovieExclusion { TmdbId = 1001, Title = "Excluded before", Year = 1999 });
        await db.SaveChangesAsync();
        return ids;
    }

    private static string Describe(BulkMovieResult r) => $"{r.MovieId} {r.Title} {r.Outcome} [{string.Join(',', r.Versions)}] {r.Detail} {r.Files} {r.Promoted}";

    /// <summary>Every row of every table, without the times at which they were written.</summary>
    private static async Task<List<string>> DumpAsync(SqliteTestDatabase database)
    {
        await using var db = database.CreateContext();
        await db.Database.OpenConnectionAsync();
        async Task<List<string>> ReadAsync(string sql)
        {
            await using var command = db.Database.GetDbConnection().CreateCommand();
            command.CommandText = sql;
            await using var reader = await command.ExecuteReaderAsync();
            var rows = new List<string>();
            while (await reader.ReadAsync())
            {
                rows.Add(string.Join('|', Enumerable.Range(0, reader.FieldCount).Where(i => reader.GetName(i) != "DateAdded" && !reader.GetName(i).EndsWith("At", StringComparison.Ordinal)).Select(i => reader.GetValue(i).ToString())));
            }

            return rows;
        }

        var dump = new List<string>();
        foreach (var table in await ReadAsync("SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE '\\_\\_%' ESCAPE '\\' ORDER BY name"))
        {
            dump.AddRange((await ReadAsync($"SELECT * FROM \"{table}\" ORDER BY 1")).Select(row => $"{table}: {System.Text.RegularExpressions.Regex.Replace(row, "\"occurredAt\":\"[^\"]*\"", string.Empty)}"));
        }

        return dump;
    }

    /// <summary>Counts the saves; <see cref="Before"/> gets that count and the events about to be saved, one per film.</summary>
    private sealed class Saves : SaveChangesInterceptor
    {
        public int Count { get; private set; }

        public Func<int, int, object?>? Before { get; init; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Count++;
            Before?.Invoke(Count, eventData.Context!.ChangeTracker.Entries<OutboxEvent>().Count(e => e.State == EntityState.Added));
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    /// <summary>Runs a write once, before the first tracked read of films: after the plan, before the delete.</summary>
    private sealed class BeforeGraph(Action write) : DbCommandInterceptor
    {
        private Action? _write = write;

        public override ValueTask<InterceptionResult<System.Data.Common.DbDataReader>> ReaderExecutingAsync(System.Data.Common.DbCommand command, CommandEventData eventData, InterceptionResult<System.Data.Common.DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("\"Overview\"", StringComparison.Ordinal))
            {
                Interlocked.Exchange(ref _write, null)?.Invoke();
            }

            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    /// <summary>Counts the transactions and runs a write once, just before one takes the write lock: after the films are loaded.</summary>
    private sealed class BeforeLock(Action write, int at = 1) : DbTransactionInterceptor
    {
        public int Count { get; private set; }

        public int? LockTimeout { get; init; }

        public override ValueTask<InterceptionResult<System.Data.Common.DbTransaction>> TransactionStartingAsync(System.Data.Common.DbConnection connection, TransactionStartingEventData eventData, InterceptionResult<System.Data.Common.DbTransaction> result, CancellationToken cancellationToken = default)
        {
            if (LockTimeout is { } seconds)
            {
                ((SqliteConnection)connection).DefaultTimeout = seconds;
            }

            if (++Count == at)
            {
                write();
            }

            return base.TransactionStartingAsync(connection, eventData, result, cancellationToken);
        }
    }
}
