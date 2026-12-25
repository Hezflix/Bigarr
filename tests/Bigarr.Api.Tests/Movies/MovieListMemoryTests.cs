using System.Net;
using System.Text.RegularExpressions;
using Bigarr.Api.Features.Movies;
using Bigarr.Api.Features.Playback;
using Bigarr.Api.Infrastructure.Decision;
using Bigarr.Api.Infrastructure.MediaServers;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Api.Tests.Auth;
using Bigarr.Api.Tests.Metadata;
using Bigarr.Api.Tests.Persistence;
using Bigarr.Domain.MediaServers;
using Bigarr.Domain.Movies;
using Bigarr.Domain.Playback;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using static Bigarr.Api.Tests.Compat.CompatTestHelpers;

namespace Bigarr.Api.Tests.Movies;

/// <summary>
/// The film list is built once and given again until something is committed or the day changes: the same list object
/// means it was reused. Whatever it says after an edit is checked in <see cref="LibraryListEquivalenceTests"/>, and
/// across a restore in the backup tests.
/// </summary>
public sealed partial class MovieListMemoryTests : IDisposable
{
    private readonly MutableTimeProvider _time = new(new DateTimeOffset(2026, 11, 8, 12, 0, 0, TimeSpan.Zero));
    private readonly ConfiguredBigarrApiFactory _factory;
    private int _touches;

    public MovieListMemoryTests()
    {
        _factory = new ConfiguredBigarrApiFactory(null, null, time: _time);
        _ = _factory.CreateClient(); // boots the app
    }

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task The_same_list_is_given_until_any_kind_of_write_is_committed()
    {
        var (movie, version) = await EditAsync(db => TestData.SeedMovieAsync(db));
        var list = await ListAsync();
        Assert.Same(list, await ListAsync());

        await ChangesAsync(db => db.Movies.Where(m => m.Id == movie.Id).ExecuteUpdateAsync(s => s.SetProperty(m => m.Title, "Bulk")));
        Assert.Equal("Bulk", Assert.Single(await ListAsync()).Title);

        await ChangesAsync(async db =>
        {
            db.MediaFiles.Add(TestData.NewFile(version, "a.mkv"));
            await db.SaveChangesAsync();
        });
        Assert.NotNull(Assert.Single((await ListAsync())[0].Versions).Size);

        // Not through the app at all: another program with the database open.
        await ChangesAsync(async _ => await OutsideAsync("UPDATE Movies SET Title = 'Outside'"));
        Assert.Equal("Outside", Assert.Single(await ListAsync()).Title);

        // The version and its file go by cascade.
        await ChangesAsync(_ => OutsideAsync("PRAGMA foreign_keys = ON; DELETE FROM Movies"));
        Assert.Empty(await ListAsync());
    }

    [Fact]
    public async Task A_rolled_back_write_changes_nothing_and_an_open_one_is_not_seen()
    {
        await EditAsync(db => TestData.SeedMovieAsync(db));
        var list = await ListAsync();

        await EditAsync(async db =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            await db.Movies.ExecuteUpdateAsync(s => s.SetProperty(m => m.Title, "Never"));
            Assert.Same(list, await ListAsync());
            await transaction.RollbackAsync();
            return 0;
        });

        Assert.Same(list, await ListAsync());
    }

    [Fact]
    public async Task The_list_of_yesterday_is_not_given_today()
    {
        await EditAsync(async db =>
        {
            var (movie, _) = await TestData.SeedMovieAsync(db);
            movie.InCinemasDate = new DateOnly(2026, 10, 1);
            movie.DigitalReleaseDate = new DateOnly(2026, 11, 9);
            return await db.SaveChangesAsync();
        });
        var before = await ListAsync();

        _time.Advance(TimeSpan.FromHours(11.9));
        Assert.Same(before, await ListAsync());
        _time.Advance(TimeSpan.FromHours(0.2));

        Assert.NotEqual(before[0].EffectiveStatus, (await ListAsync())[0].EffectiveStatus);
    }

    [Fact]
    public async Task A_list_overtaken_by_a_write_is_not_kept()
    {
        var memory = Memory();
        var overtaken = await memory.GetAsync(async _ =>
        {
            await EditAsync(db => TestData.SeedMovieAsync(db));
            return [];
        }, CancellationToken.None);
        Assert.Empty(overtaken);

        List<MovieSummary> next = [];
        Assert.Same(next, await memory.GetAsync(_ => Task.FromResult(next), CancellationToken.None));
        Assert.Same(next, await memory.GetAsync(_ => throw new InvalidOperationException("Built again."), CancellationToken.None));
    }

    [Fact]
    public async Task Requests_during_a_build_share_it()
    {
        var memory = Memory();
        var builds = 0;
        var gate = new TaskCompletionSource<List<MovieSummary>>();
        var requests = Enumerable.Range(0, 5).Select(_ => memory.GetAsync(_ =>
        {
            builds++;
            return gate.Task;
        }, CancellationToken.None)).ToList();
        gate.SetResult([]);

        var lists = await Task.WhenAll(requests);

        Assert.Equal(1, builds);
        Assert.All(lists, l => Assert.Same(lists[0], l));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_build_that_is_cancelled_or_fails_only_ends_its_own_request(bool cancelled)
    {
        var memory = Memory();
        var gate = new TaskCompletionSource<List<MovieSummary>>();
        var first = memory.GetAsync(_ => gate.Task, CancellationToken.None);
        List<MovieSummary> own = [];
        var second = memory.GetAsync(_ => Task.FromResult(own), CancellationToken.None);
        Assert.False(second.IsCompleted);

        if (cancelled)
        {
            gate.SetCanceled();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        }
        else
        {
            gate.SetException(new InvalidOperationException("The query failed."));
            await Assert.ThrowsAsync<InvalidOperationException>(() => first);
        }

        Assert.Same(own, await second);
        Assert.Same(own, await memory.GetAsync(_ => Task.FromResult(own), CancellationToken.None));
    }

    [Fact]
    public async Task A_waiting_request_can_leave_without_the_build()
    {
        var memory = Memory();
        var gate = new TaskCompletionSource<List<MovieSummary>>();
        var first = memory.GetAsync(_ => gate.Task, CancellationToken.None);
        using var gone = new CancellationTokenSource();
        var second = memory.GetAsync(_ => gate.Task, gone.Token);

        await gone.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);

        List<MovieSummary> list = [];
        gate.SetResult(list);
        Assert.Same(list, await first);
        Assert.Same(list, await memory.GetAsync(_ => throw new InvalidOperationException("Built again."), CancellationToken.None));
    }

    [Fact]
    public async Task A_library_too_large_to_hold_is_built_each_time()
    {
        var memory = Memory();
        var list = Enumerable.Repeat<MovieSummary>(null!, MovieListMemory.MaximumFilms + 1).ToList();
        Assert.Same(list, await memory.GetAsync(_ => Task.FromResult(list), CancellationToken.None));

        List<MovieSummary> next = [];
        Assert.Same(next, await memory.GetAsync(_ => Task.FromResult(next), CancellationToken.None));
    }

    [Fact]
    public async Task Two_apps_on_one_database_see_each_others_writes_and_two_databases_stay_apart()
    {
        await EditAsync(db => TestData.SeedMovieAsync(db));
        using var twin = new ConfiguredBigarrApiFactory(_factory.ConfigDirectory, null, deleteOnDispose: false, time: _time);
        using var other = new ConfiguredBigarrApiFactory(null, null, time: _time);
        _ = twin.CreateClient();
        _ = other.CreateClient();
        var list = await ListAsync();
        Assert.Empty(await ListAsync(other));

        await EditAsync(db => db.Movies.ExecuteUpdateAsync(s => s.SetProperty(m => m.Title, "From the twin")), twin);

        Assert.Equal("From the twin", Assert.Single(await ListAsync()).Title);
        Assert.Equal("From the twin", Assert.Single(await ListAsync(twin)).Title);
        Assert.NotSame(list, await ListAsync());
        Assert.Empty(await ListAsync(other));
    }

    [Fact]
    public async Task Over_http_the_bytes_are_the_same_and_a_signed_out_client_gets_none()
    {
        await EditAsync(db => TestData.SeedMovieAsync(db));
        var session = await SessionAsync(_factory);
        var first = await session.GetByteArrayAsync("/api/v1/movies");

        Assert.Equal(first, await session.GetByteArrayAsync("/api/v1/movies"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await _factory.CreateAnonymousClient().GetAsync("/api/v1/movies")).StatusCode);
    }

    [Fact]
    public async Task A_stream_that_goes_on_leaves_the_list_alone_and_its_end_does_not()
    {
        var (server, movie) = await PlayingAsync();
        var list = await ListAsync();

        await PlexSaysAsync(server, "playing", 60_000);
        await PlexSaysAsync(server, "paused", 90_000);
        Assert.Same(list, await ListAsync());
        Assert.Equal(90_000, await EditAsync(db => db.PlaybackSessions.Select(s => s.ViewOffsetMs).SingleAsync()));

        await PlexSaysAsync(server, "playing", 90_000);
        _time.Advance(TimeSpan.FromHours(1));
        await PlexSaysAsync(server, "stopped", 3_000_000);
        Assert.Equal(1, await EditAsync(db => db.Plays.CountAsync()));
        Assert.Equal(1, Assert.Single(await ListAsync()).Plays);
        Assert.Equal(movie, (await ListAsync())[0].Id);
    }

    [Fact]
    public async Task An_app_that_polls_with_a_key_leaves_the_list_alone()
    {
        var (client, _) = await KeyClientAsync(_factory, await SessionAsync(_factory), "poller", "default", header: true);
        var list = await ListAsync();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/radarr/api/v3/system/status")).StatusCode);

        Assert.NotNull(await EditAsync(db => db.ApiKeys.Select(k => k.LastUsedAt).SingleAsync()));
        Assert.Same(list, await ListAsync());
    }

    [Fact]
    public async Task A_task_that_changes_nothing_leaves_the_list_alone()
    {
        var session = await SessionAsync(_factory);
        await EditAsync(db => TestData.SeedMovieAsync(db));
        var list = await ListAsync();

        Assert.Equal(HttpStatusCode.OK, (await session.PostAsync("/api/v1/system/tasks/requestAvailability/run", null)).StatusCode);

        Assert.True(await EditAsync(db => db.ScheduledJobs.AnyAsync(j => j.Name == "requestAvailability" && j.LastRunAt != null)));
        Assert.Same(list, await ListAsync());
    }

    [Fact]
    public async Task A_write_apart_does_not_hide_the_one_of_someone_else()
    {
        await EditAsync(db => TestData.SeedMovieAsync(db));
        var data = _factory.Services.GetRequiredService<DataVersion>();
        var before = data.Current();

        // Before, and after, the write itself: both inside what the writing connection watches.
        foreach (var early in new[] { true, false })
        {
            before = data.Current();
            await EditAsync(async db =>
            {
                await data.WriteApartAsync(db, async () =>
                {
                    if (early)
                    {
                        await OutsideAsync("UPDATE Movies SET Year = Year + 1");
                    }

                    await TouchAsync(db);
                    if (!early)
                    {
                        await OutsideAsync("UPDATE Movies SET Year = Year + 1");
                    }
                }, CancellationToken.None);
                return 0;
            });
            Assert.NotEqual(before, data.Current());
        }

        // Alone, it leaves the version; the next write of anyone still counts.
        before = data.Current();
        await EditAsync(async db =>
        {
            await data.WriteApartAsync(db, () => TouchAsync(db), CancellationToken.None);
            return 0;
        });
        Assert.Equal(before, data.Current());
        await EditAsync(TouchAsync);
        Assert.NotEqual(before, data.Current());
        before = data.Current();
        await OutsideAsync("UPDATE Movies SET Year = Year + 1");
        Assert.NotEqual(before, data.Current());
    }

    [Fact]
    public async Task Writes_from_many_connections_at_once_are_never_missed()
    {
        await EditAsync(db => TestData.SeedMovieAsync(db));
        var data = _factory.Services.GetRequiredService<DataVersion>();
        using var stop = new CancellationTokenSource();
        var apart = Enumerable.Range(0, 2).Select(_ => Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                await EditAsync(async db =>
                {
                    await data.WriteApartAsync(db, () => TouchAsync(db), CancellationToken.None);
                    return 0;
                });
            }
        })).ToList();
        try
        {
            for (var year = 2000; year < 2150; year++)
            {
                await EditAsync(db => db.Movies.ExecuteUpdateAsync(s => s.SetProperty(m => m.Year, year)));
                Assert.Equal(year, Assert.Single(await ListAsync()).Year);
            }
        }
        finally
        {
            await stop.CancelAsync();
            await Task.WhenAll(apart);
        }
    }

    /// <summary>The proof <see cref="DataVersion.WriteApartAsync"/> rests on: the list reads neither the sessions, the keys nor the jobs.</summary>
    [Fact]
    public async Task The_list_reads_none_of_the_tables_written_apart()
    {
        await EditAsync(async db =>
        {
            var (_, version) = await TestData.SeedMovieAsync(db);
            db.MediaFiles.Add(TestData.NewFile(version, "a.mkv"));
            return await db.SaveChangesAsync();
        });
        var sql = new List<string>();
        var options = new DbContextOptionsBuilder<BigarrDbContext>().UseSqlite(ConnectionString).LogTo(sql.Add, [Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.CommandExecuted]).Options;
        await using var db = new BigarrDbContext(options);

        await new MovieSummaryQuery(db, new CustomFormatScorer(db, NullLogger<CustomFormatScorer>.Instance), new FileFormatMatches(), Memory(), _time).ListAsync(CancellationToken.None);

        var tables = sql.SelectMany(s => TableRegex().Matches(s)).Select(m => m.Groups[1].Value).Distinct().Order().ToList();
        Assert.Contains("Movies", tables);
        Assert.Contains("Plays", tables);
        Assert.DoesNotContain("PlaybackSessions", tables);
        Assert.DoesNotContain("ApiKeys", tables);
        Assert.DoesNotContain("ScheduledJobs", tables);
    }

    [GeneratedRegex("(?:FROM|JOIN) \"(\\w+)\"")]
    private static partial Regex TableRegex();

    private string ConnectionString => $"Data Source={Path.Combine(_factory.ConfigDirectory, "bigarr.db")};Pooling=False";

    private MovieListMemory Memory() => new(_factory.Services.GetRequiredService<DataVersion>(), _time);

    /// <summary>A request of its own.</summary>
    private async Task<List<MovieSummary>> ListAsync(BigarrApiFactory? factory = null)
    {
        using var scope = (factory ?? _factory).Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<MovieSummaryQuery>().ListAsync(CancellationToken.None);
    }

    private async Task<T> EditAsync<T>(Func<BigarrDbContext, Task<T>> edit, BigarrApiFactory? factory = null)
    {
        using var scope = (factory ?? _factory).Services.CreateScope();
        return await edit(scope.ServiceProvider.GetRequiredService<BigarrDbContext>());
    }

    private async Task ChangesAsync(Func<BigarrDbContext, Task> edit)
    {
        var before = await ListAsync();
        await EditAsync(async db =>
        {
            await edit(db);
            return 0;
        });
        var after = await ListAsync();
        Assert.NotSame(before, after);
        Assert.Same(after, await ListAsync());
    }

    /// <summary>A real change each time: SQLite writes nothing for an update to the value already there.</summary>
    private Task<int> TouchAsync(BigarrDbContext db)
    {
        var next = DateTime.UnixEpoch.AddSeconds(Interlocked.Increment(ref _touches));
        return db.Users.ExecuteUpdateAsync(s => s.SetProperty(u => u.CreatedAt, next));
    }

    private async Task OutsideAsync(string sql)
    {
        await using var connection = new SqliteConnection(ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>A film being played since now, as the tracker opened it.</summary>
    private Task<(MediaServer Server, int MovieId)> PlayingAsync() => EditAsync(async db =>
    {
        var (movie, version) = await TestData.SeedMovieAsync(db);
        var server = new MediaServer { Name = "Plex", Url = "http://127.0.0.1:9", Token = "x", Enabled = false };
        var now = _time.GetUtcNow().UtcDateTime;
        db.PlaybackSessions.Add(new PlaybackSession
        {
            MediaServer = server,
            SessionKey = "1",
            RatingKey = "100",
            User = new MediaServerUser { MediaServer = server, ExternalId = "7", Name = "dana", FirstSeenAt = now },
            Item = new MediaServerItem { MediaServer = server, RatingKey = "100", Kind = MediaItemKind.Movie, Title = movie.Title, DurationMs = 6_000_000, FirstSeenAt = now },
            StartedAt = now,
            LastSeenAt = now,
            MovieId = movie.Id,
            VersionId = version.Id,
            VersionName = version.Name,
        });
        await db.SaveChangesAsync();
        return (server, movie.Id);
    });

    private async Task PlexSaysAsync(MediaServer server, string state, long offsetMs)
    {
        using var scope = _factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<PlaybackTracker>().OnEventAsync(server, new PlexPlayingEvent("1", "100", state, offsetMs), CancellationToken.None);
    }
}
