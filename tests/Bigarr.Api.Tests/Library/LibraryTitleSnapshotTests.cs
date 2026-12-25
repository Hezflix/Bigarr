using System.Net.Http.Json;
using System.Text.Json;
using Bigarr.Api.Features.Library;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Api.Tests.Auth;
using Bigarr.Domain.Library;
using Bigarr.Domain.Movies;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TvSeries = Bigarr.Domain.Tv.Series;

namespace Bigarr.Api.Tests.Library;

/// <summary>The library search answers from titles kept in memory: whatever writes a title, the next search must see it.</summary>
public sealed class LibraryTitleSnapshotTests : IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private readonly BigarrApiFactory _factory = new();
    private HttpClient? _client;

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task Titles_are_read_once_however_many_searches_follow()
    {
        await WriteAsync(db => AddAsync(db, Film(1, "Alpha"), Show(1, "Alphabet")));
        await ClientAsync(); // Signing in writes too.
        var (movies, series) = await TitlesAsync();

        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(["Alpha", "Alphabet"], await SearchAsync("alpha"));
        }

        Assert.Equal(["Alphabet"], await SearchAsync("alpha&kind=series"));
        var after = await TitlesAsync();
        Assert.Same(movies, after.Movies);
        Assert.Same(series, after.Series);
    }

    [Fact]
    public async Task Every_kind_of_write_shows_in_the_next_search()
    {
        Assert.Empty(await SearchAsync("alpha"));
        await WriteAsync(db => AddAsync(db, Film(1, "Alpha"), Show(1, "Alphabet")));
        Assert.Equal(["Alpha", "Alphabet"], await SearchAsync("alpha"));

        // A save: the title, the year, the alternative titles.
        await WriteAsync(async db =>
        {
            var film = await db.Movies.SingleAsync();
            film.Title = "Bravo";
            film.Year = 1951;
            (await db.Series.SingleAsync()).AlternativeTitles = [new AlternativeTitle("Bravery", "en")];
            await db.SaveChangesAsync();
        });
        Assert.Equal(["Alphabet"], await SearchAsync("alpha"));
        Assert.Equal(["Bravo", "Alphabet"], await SearchAsync("brav"));
        Assert.Equal(["Bravo"], await SearchAsync("bravo%201951"));

        // A synchronous save.
        await WriteAsync(db =>
        {
            db.Movies.Single().OriginalTitle = "Charlie";
            db.SaveChanges();
            return Task.CompletedTask;
        });
        Assert.Equal(["Bravo"], await SearchAsync("charlie"));

        // Without the change tracker.
        await WriteAsync(db => db.Movies.ExecuteUpdateAsync(s => s.SetProperty(m => m.Title, "Delta")));
        Assert.Equal(["Delta"], await SearchAsync("delta"));
        await WriteAsync(db => db.Database.ExecuteSqlRawAsync("update series set title = 'Deltaplane'"));
        Assert.Equal(["Delta", "Deltaplane"], await SearchAsync("delta"));

        // SQL that writes and returns rows.
        await WriteAsync(async db => Assert.Single(await db.Movies.FromSql($"update Movies set Title = 'Echo' returning *").AsNoTracking().ToListAsync()));
        Assert.Equal(["Echo"], await SearchAsync("echo"));
        await WriteAsync(async db => Assert.Single(await db.Database.SqlQuery<int>($"update Movies set Title = 'Delta' returning Id").ToListAsync()));
        Assert.Equal(["Delta", "Deltaplane"], await SearchAsync("delta"));

        await WriteAsync(db => db.Series.ExecuteDeleteAsync());
        Assert.Equal(["Delta"], await SearchAsync("delta"));
        await WriteAsync(async db =>
        {
            db.Movies.Remove(await db.Movies.SingleAsync());
            await db.SaveChangesAsync();
        });
        Assert.Empty(await SearchAsync("delta"));
    }

    /// <summary>To SQLite, a connection the application knows nothing of is what another process editing the file is.</summary>
    [Fact]
    public async Task A_write_from_outside_the_application_shows_in_the_next_search()
    {
        await WriteAsync(db => AddAsync(db, Film(1, "Alpha"), Show(1, "Alphabet")));
        Assert.Equal(["Alpha", "Alphabet"], await SearchAsync("alpha"));

        await using var outside = new SqliteConnection($"Data Source={Path.Combine(_factory.ConfigDirectory, "bigarr.db")};Pooling=False");
        await outside.OpenAsync();
        for (var i = 0; i < 5; i++)
        {
            await ExecuteAsync(outside, $"UPDATE Movies SET Title = 'Outside {i}'");
            Assert.Equal([$"Outside {i}"], await SearchAsync("outside"));
        }

        await ExecuteAsync(outside, "DELETE FROM Series");
        Assert.Empty(await SearchAsync("alphabet"));

        // Not committed: not seen.
        await ExecuteAsync(outside, "BEGIN IMMEDIATE; UPDATE Movies SET Title = 'Undone'");
        Assert.Empty(await SearchAsync("undone"));
        await ExecuteAsync(outside, "ROLLBACK");
        Assert.Equal(["Outside 4"], await SearchAsync("outside"));
    }

    [Fact]
    public async Task Writes_of_something_else_fold_nothing_again()
    {
        await WriteAsync(db => AddAsync(db, Film(1, "Alpha"), Show(1, "Alphabet")));
        var before = await TitlesAsync();

        await WriteAsync(async db =>
        {
            // What a metadata refresh writes when no title changed, and rows that only belong to a film.
            var film = await db.Movies.SingleAsync();
            film.LastMetadataRefreshAt = DateTime.UtcNow;
            film.Overview = "New";
            film.Images = [new MediaImage(ImageType.Poster, "https://images.example/new.jpg")];
            db.MovieExclusions.Add(new MovieExclusion { TmdbId = 7, Title = "Movies and Series" });
            await db.SaveChangesAsync();
        });

        var after = await TitlesAsync();
        Assert.Same(Assert.Single(before.Movies), Assert.Single(after.Movies));
        Assert.Same(Assert.Single(before.Series), Assert.Single(after.Series));
    }

    [Fact]
    public async Task A_transaction_counts_when_it_commits_and_not_when_it_is_undone()
    {
        await WriteAsync(db => AddAsync(db, Film(1, "Alpha")));
        await SearchAsync("alpha");

        await WriteAsync(async db =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            await AddAsync(db, Film(2, "Alphaville"));
            await db.Movies.Where(m => m.TmdbId == 1).ExecuteUpdateAsync(s => s.SetProperty(m => m.Title, "Alphonse"));

            // Written, not committed: another search still sees the library as it was.
            Assert.Equal(["Alpha"], await SearchAsync("alph"));

            await transaction.CommitAsync();
        });
        Assert.Equal(["Alphaville", "Alphonse"], await SearchAsync("alph"));
        var (movies, _) = await TitlesAsync();

        await WriteAsync(async db =>
        {
            await using (var rolledBack = await db.Database.BeginTransactionAsync())
            {
                await db.Movies.ExecuteDeleteAsync();
                await rolledBack.RollbackAsync();
            }

            // Left without a commit, as an exception does.
            await using (await db.Database.BeginTransactionAsync())
            {
                await db.Movies.ExecuteDeleteAsync();
            }
        });
        Assert.Equal(["Alphaville", "Alphonse"], await SearchAsync("alph"));
        Assert.Same(movies, (await TitlesAsync()).Movies);
    }

    [Fact]
    public async Task A_write_during_the_read_makes_the_next_search_read_again()
    {
        await WriteAsync(db => AddAsync(db, Film(1, "Alpha")));
        var gate = new GatedScopes(_factory.Services.GetRequiredService<IServiceScopeFactory>());
        using var snapshot = new LibraryTitleSnapshot(gate);
        Assert.Equal(["Alpha"], await MoviesAsync(snapshot));
        await WriteAsync(db => db.Movies.ExecuteUpdateAsync(s => s.SetProperty(m => m.Title, "Bravo")));

        gate.Hold();
        var during = MoviesAsync(snapshot);
        await gate.Held;
        await WriteAsync(db => AddAsync(db, Film(2, "Charlie")));
        var after = await snapshot.GetAsync(LibraryItemKind.Movie, CancellationToken.None);
        Assert.Equal(["Bravo", "Charlie"], after.Select(t => t.Title));

        // The late read does not replace the newer one.
        gate.Release();
        Assert.Contains("Bravo", await during);
        Assert.Same(after, await snapshot.GetAsync(LibraryItemKind.Movie, CancellationToken.None));
    }

    [Fact]
    public async Task Every_commit_is_seen_while_others_search()
    {
        var snapshot = _factory.Services.GetRequiredService<LibraryTitleSnapshot>();
        using var stop = new CancellationTokenSource();
        var searches = Enumerable.Range(0, 3).Select(_ => Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                await snapshot.GetAsync(LibraryItemKind.Movie, CancellationToken.None);
            }
        })).ToList();

        for (var i = 1; i <= 60; i++)
        {
            await WriteAsync(db => AddAsync(db, Film(i, $"Film {i}")));
            Assert.Equal(i, (await snapshot.GetAsync(LibraryItemKind.Movie, CancellationToken.None)).Length);
        }

        await stop.CancelAsync();
        await Task.WhenAll(searches);
    }

    [Fact]
    public async Task Searches_share_the_first_read_and_one_given_up_does_not_stop_it()
    {
        await WriteAsync(db => AddAsync(db, Film(1, "Alpha")));
        var gate = new GatedScopes(_factory.Services.GetRequiredService<IServiceScopeFactory>());
        using var snapshot = new LibraryTitleSnapshot(gate);
        await snapshot.GetAsync(LibraryItemKind.Series, CancellationToken.None);

        gate.Hold();
        using var cancel = new CancellationTokenSource();
        var givenUp = snapshot.GetAsync(LibraryItemKind.Movie, cancel.Token);
        var others = Enumerable.Range(0, 5).Select(_ => snapshot.GetAsync(LibraryItemKind.Movie, CancellationToken.None)).ToList();
        await gate.Held;
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => givenUp);

        gate.Release();
        var titles = await Task.WhenAll(others);
        Assert.Equal("Alpha", Assert.Single(titles[0]).Title);
        Assert.All(titles, t => Assert.Same(titles[0], t));
    }

    [Fact]
    public async Task Reading_again_keeps_what_did_not_change()
    {
        await WriteAsync(db => AddAsync(db, Film(1, "Alpha"), Film(2, "Bravo"), Film(3, "Charlie"), Film(4, "Delta")));
        var snapshot = _factory.Services.GetRequiredService<LibraryTitleSnapshot>();
        var before = await snapshot.GetAsync(LibraryItemKind.Movie, CancellationToken.None);

        await WriteAsync(async db =>
        {
            await db.Movies.Where(m => m.TmdbId == 1).ExecuteDeleteAsync();
            (await db.Movies.SingleAsync(m => m.TmdbId == 2)).Year = 1999;
            (await db.Movies.SingleAsync(m => m.TmdbId == 3)).AlternativeTitles = [new AlternativeTitle("Echo", "en")];
            await db.SaveChangesAsync();
        });
        var after = await snapshot.GetAsync(LibraryItemKind.Movie, CancellationToken.None);

        Assert.Equal([("Bravo", 1999), ("Charlie", null), ("Delta", (int?)null)], after.Select(t => (t.Title, t.Year)));
        Assert.Equal([false, false, true], after.Select(t => before.Contains(t)));
        Assert.Equal(["Charlie"], await SearchAsync("echo"));
    }

    [Fact]
    public async Task A_large_library_keeps_each_title_with_its_film()
    {
        await WriteAsync(db => AddAsync(db, [.. Enumerable.Range(1, 1200).Select(i => Film(i, $"Film {i}"))]));
        var (before, _) = await TitlesAsync();
        await WriteAsync(db => db.Movies.Where(m => m.TmdbId == 600).ExecuteUpdateAsync(s => s.SetProperty(m => m.Title, "Alpha")));
        var (after, _) = await TitlesAsync();

        Assert.Equal(Enumerable.Range(1, 1200).Select(i => $"Film {i}"), before.OrderBy(t => t.Id).Select(t => t.Title));
        Assert.Equal(["Alpha"], after.Except(before).Select(t => t.Title));
        Assert.Equal(["Alpha"], await SearchAsync("alpha"));
    }

    [Fact]
    public async Task A_read_that_failed_is_tried_again()
    {
        await WriteAsync(db => AddAsync(db, Film(1, "Alpha")));
        var gate = new GatedScopes(_factory.Services.GetRequiredService<IServiceScopeFactory>());
        using var snapshot = new LibraryTitleSnapshot(gate);
        await snapshot.GetAsync(LibraryItemKind.Series, CancellationToken.None);

        gate.FailNext();
        await Assert.ThrowsAsync<InvalidOperationException>(() => snapshot.GetAsync(LibraryItemKind.Movie, CancellationToken.None));

        Assert.Single(await snapshot.GetAsync(LibraryItemKind.Movie, CancellationToken.None));
    }

    [Fact]
    public async Task Two_applications_in_one_process_keep_their_own_titles()
    {
        using var other = new BigarrApiFactory();
        await WriteAsync(db => AddAsync(db, Film(1, "Alpha")));
        await using (var scope = other.Services.CreateAsyncScope())
        {
            await AddAsync(scope.ServiceProvider.GetRequiredService<BigarrDbContext>(), Film(1, "Bravo"));
        }

        var here = await _factory.Services.GetRequiredService<LibraryTitleSnapshot>().GetAsync(LibraryItemKind.Movie, CancellationToken.None);
        var there = await other.Services.GetRequiredService<LibraryTitleSnapshot>().GetAsync(LibraryItemKind.Movie, CancellationToken.None);

        Assert.Equal(("Alpha", "Bravo"), (Assert.Single(here).Title, Assert.Single(there).Title));
    }

    private static Movie Film(int tmdbId, string title) => new() { TmdbId = tmdbId, Title = title, SortTitle = title };

    private static TvSeries Show(int tvdbId, string title) => new() { TvdbId = tvdbId, Title = title, SortTitle = title };

    private static async Task AddAsync(BigarrDbContext db, params object[] items)
    {
        var root = await db.RootFolders.FirstOrDefaultAsync() ?? db.RootFolders.Add(new RootFolder { Path = "/data/library" }).Entity;
        foreach (var item in items)
        {
            if (item is Movie film)
            {
                film.DefaultRootFolder = root;
            }
            else if (item is TvSeries show)
            {
                show.DefaultRootFolder = root;
            }

            db.Add(item);
        }

        await db.SaveChangesAsync();
    }

    private async Task WriteAsync(Func<BigarrDbContext, Task> write)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        await write(scope.ServiceProvider.GetRequiredService<BigarrDbContext>());
    }

    private async Task<HttpClient> ClientAsync()
    {
        if (_client is null)
        {
            _client = _factory.CreateClientWithCookies();
            (await _client.PostAsJsonAsync("/api/v1/auth/login", new { username = BigarrApiFactory.AdminUsername, password = BigarrApiFactory.AdminPassword })).EnsureSuccessStatusCode();
        }

        return _client;
    }

    private async Task<List<string>> SearchAsync(string term)
    {
        var client = await ClientAsync();
        return [.. (await client.GetFromJsonAsync<LibrarySearchResponse>("/api/v1/library/search?term=" + term, Json))!.Items.Select(i => i.Title)];
    }

    private async Task<(FoldedTitles[] Movies, FoldedTitles[] Series)> TitlesAsync()
    {
        var snapshot = _factory.Services.GetRequiredService<LibraryTitleSnapshot>();
        return (await snapshot.GetAsync(LibraryItemKind.Movie, CancellationToken.None), await snapshot.GetAsync(LibraryItemKind.Series, CancellationToken.None));
    }

    private static async Task<List<string>> MoviesAsync(LibraryTitleSnapshot snapshot) =>
        [.. (await snapshot.GetAsync(LibraryItemKind.Movie, CancellationToken.None)).Select(t => t.Title)];

    private static async Task ExecuteAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>Holds or fails the next read of a snapshot, which opens a scope as it starts.</summary>
    private sealed class GatedScopes(IServiceScopeFactory inner) : IServiceScopeFactory
    {
        private readonly TaskCompletionSource _held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly ManualResetEventSlim _release = new();
        private int _hold;
        private int _fail;

        public Task Held => _held.Task.WaitAsync(TimeSpan.FromSeconds(30));

        public void Hold() => Volatile.Write(ref _hold, 1);

        public void Release() => _release.Set();

        public void FailNext() => Volatile.Write(ref _fail, 1);

        public IServiceScope CreateScope()
        {
            if (Interlocked.Exchange(ref _fail, 0) == 1)
            {
                throw new InvalidOperationException("The read failed.");
            }

            if (Interlocked.Exchange(ref _hold, 0) == 1)
            {
                _held.TrySetResult();
                Assert.True(_release.Wait(TimeSpan.FromSeconds(30)));
            }

            return inner.CreateScope();
        }
    }
}
