using System.Data.Common;
using System.Net.Http.Json;
using System.Text.Json;
using Bigarr.Api.Features.Library;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Api.Tests.Auth;
using Bigarr.Domain.Library;
using Bigarr.Domain.Movies;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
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

    private readonly TitleReads _reads = new();
    private readonly GatedFactory _factory;
    private HttpClient? _client;

    public LibraryTitleSnapshotTests() => _factory = new GatedFactory(_reads);

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task Titles_are_read_once_however_many_searches_follow()
    {
        await WriteAsync(db => AddAsync(db, Film(1, "Alpha"), Show(1, "Alphabet")));

        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(["Alpha", "Alphabet"], await SearchAsync("alpha"));
        }

        Assert.Equal(["Alphabet"], await SearchAsync("alpha&kind=series"));
        Assert.Equal((1, 1), (_reads.Movies, _reads.Series));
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

        await WriteAsync(db => db.Series.ExecuteDeleteAsync());
        Assert.Equal(["Delta"], await SearchAsync("delta"));
        await WriteAsync(async db =>
        {
            db.Movies.Remove(await db.Movies.SingleAsync());
            await db.SaveChangesAsync();
        });
        Assert.Empty(await SearchAsync("delta"));
    }

    [Fact]
    public async Task Other_writes_and_the_other_kind_keep_the_titles_in_memory()
    {
        await WriteAsync(db => AddAsync(db, Film(1, "Alpha"), Show(1, "Alphabet")));
        await SearchAsync("alpha");

        await WriteAsync(async db =>
        {
            // What a metadata refresh writes when no title changed, and rows that only belong to a film.
            var film = await db.Movies.SingleAsync();
            film.LastMetadataRefreshAt = DateTime.UtcNow;
            film.Overview = "New";
            film.Images = [new MediaImage(ImageType.Poster, "https://images.example/new.jpg")];
            db.MovieExclusions.Add(new MovieExclusion { TmdbId = 7, Title = "Movies and Series" });
            await db.SaveChangesAsync();
            await db.Series.ExecuteUpdateAsync(s => s.SetProperty(x => x.RefreshRefusedDetail, "refused"));
        });
        Assert.Equal(["Alpha", "Alphabet"], await SearchAsync("alpha"));
        Assert.Equal((1, 1), (_reads.Movies, _reads.Series));

        await WriteAsync(db => AddAsync(db, Film(2, "Alphaville")));
        Assert.Equal(["Alpha", "Alphabet", "Alphaville"], await SearchAsync("alpha"));
        Assert.Equal((2, 1), (_reads.Movies, _reads.Series));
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

            // Written, not committed: another search still sees the library as it was, from memory.
            Assert.Equal(["Alpha"], await SearchAsync("alph"));
            Assert.Equal(1, _reads.Movies);

            await transaction.CommitAsync();
        });
        Assert.Equal(["Alphaville", "Alphonse"], await SearchAsync("alph"));
        Assert.Equal(2, _reads.Movies);

        await WriteAsync(async db =>
        {
            await using (var rolledBack = await db.Database.BeginTransactionAsync())
            {
                await db.Movies.ExecuteDeleteAsync();
                await rolledBack.RollbackAsync();
            }

            // Left without a commit, as an exception does; the same context then commits something else.
            await using (await db.Database.BeginTransactionAsync())
            {
                await db.Movies.ExecuteDeleteAsync();
            }

            await using var other = await db.Database.BeginTransactionAsync();
            await db.MovieExclusions.ExecuteDeleteAsync();
            await other.CommitAsync();
        });
        Assert.Equal(["Alphaville", "Alphonse"], await SearchAsync("alph"));
        Assert.Equal(2, _reads.Movies);
    }

    [Fact]
    public async Task A_write_during_the_read_makes_the_next_search_read_again()
    {
        await WriteAsync(db => AddAsync(db, Film(1, "Alpha")));
        await ClientAsync();

        _reads.Hold();
        var during = SearchAsync("alpha&kind=movie");
        await _reads.Held;

        // The held read has started on the database as it is now; this commit is not in it.
        await WriteAsync(db => AddAsync(db, Film(2, "Alphaville")));
        var after = SearchAsync("alpha&kind=movie");
        Assert.Equal(["Alpha", "Alphaville"], await after);

        _reads.Release();
        Assert.Equal(["Alpha"], await during);

        // The late read did not replace the newer one.
        Assert.Equal(["Alpha", "Alphaville"], await SearchAsync("alpha&kind=movie"));
        Assert.Equal(2, _reads.Movies);
    }

    [Fact]
    public async Task Searches_share_the_first_read_and_one_given_up_does_not_stop_it()
    {
        await WriteAsync(db => AddAsync(db, Film(1, "Alpha")));
        var snapshot = _factory.Services.GetRequiredService<LibraryTitleSnapshot>();

        _reads.Hold();
        using var cancel = new CancellationTokenSource();
        var givenUp = snapshot.GetAsync(LibraryItemKind.Movie, cancel.Token);
        var others = Enumerable.Range(0, 5).Select(_ => snapshot.GetAsync(LibraryItemKind.Movie, CancellationToken.None)).ToList();
        await _reads.Held;
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => givenUp);

        _reads.Release();
        foreach (var titles in await Task.WhenAll(others))
        {
            Assert.Equal("Alpha", Assert.Single(titles).Title);
        }

        Assert.Equal(1, _reads.Movies);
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
    public async Task A_read_that_failed_is_tried_again()
    {
        await WriteAsync(db => AddAsync(db, Film(1, "Alpha")));
        var snapshot = _factory.Services.GetRequiredService<LibraryTitleSnapshot>();

        _reads.FailNext();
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

    [Theory]
    [InlineData("INSERT INTO \"Movies\" (\"TmdbId\") VALUES (@p0) RETURNING \"Id\";", true, false)]
    [InlineData("UPDATE \"Movies\" SET \"Overview\" = @p0, \"Year\" = @p1 WHERE \"Id\" = @p2 RETURNING 1;", true, false)]
    [InlineData("UPDATE \"Series\" AS \"s\" SET \"AlternativeTitles\" = @p", false, true)]
    [InlineData("delete from series where id = 1", false, true)]
    [InlineData("UPDATE Movies SET Overview = NULL; DELETE FROM Series", true, true)]
    [InlineData("UPDATE \"Movies\" SET \"SortTitle\" = @p0, \"Overview\" = @p1 WHERE \"Id\" = @p2 RETURNING 1;", false, false)]
    [InlineData("INSERT INTO \"MovieVersions\" (\"MovieId\") VALUES (@p0)", false, false)]
    [InlineData("DELETE FROM \"SeriesVersions\" WHERE \"SeriesId\" = @p0", false, false)]
    [InlineData("UPDATE \"MediaServerItems\" SET \"Title\" = @p0 WHERE \"Id\" = @p1", false, false)]
    public void Statements_that_may_write_titles_are_told_apart(string sql, bool movies, bool series) =>
        Assert.Equal((movies, series), LibraryTitleChanges.TitlesWritten(sql));

    /// <summary>The statements are read by name: a table or column renamed in the model must be renamed there too.</summary>
    [Theory]
    [InlineData(typeof(Movie), true, false)]
    [InlineData(typeof(TvSeries), false, true)]
    public void The_model_still_uses_the_names_looked_for(Type entity, bool movies, bool series)
    {
        using var scope = _factory.Services.CreateScope();
        var model = scope.ServiceProvider.GetRequiredService<BigarrDbContext>().Model.FindEntityType(entity)!;

        foreach (var property in new[] { nameof(Movie.Title), nameof(Movie.OriginalTitle), nameof(Movie.Year), nameof(Movie.AlternativeTitles) })
        {
            Assert.Equal((movies, series), LibraryTitleChanges.TitlesWritten($"UPDATE \"{model.GetTableName()}\" SET \"{model.FindProperty(property)!.GetColumnName()}\" = @p0"));
        }

        // Nor may a parent row take films or series with it in the database, out of sight.
        Assert.DoesNotContain(model.GetForeignKeys(), k => k.DeleteBehavior is DeleteBehavior.Cascade or DeleteBehavior.SetNull);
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

    private sealed class GatedFactory(IInterceptor reads) : BigarrApiFactory(null, null)
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services => services.ConfigureDbContext<BigarrDbContext>(options => options.AddInterceptors(reads)));
        }
    }

    /// <summary>Counts the reads of every title, and can hold or fail the next one.</summary>
    private sealed class TitleReads : DbCommandInterceptor
    {
        private TaskCompletionSource _held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _movies;
        private int _series;
        private int _hold;
        private int _fail;

        public int Movies => Volatile.Read(ref _movies);

        public int Series => Volatile.Read(ref _series);

        public Task Held => _held.Task.WaitAsync(TimeSpan.FromSeconds(30));

        public void Hold() => Volatile.Write(ref _hold, 1);

        public void Release() => _release.TrySetResult();

        public void FailNext() => Volatile.Write(ref _fail, 1);

        public override async ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData, DbDataReader result, CancellationToken cancellationToken = default)
        {
            var sql = command.CommandText;
            if (!sql.Contains("\"AlternativeTitles\"", StringComparison.Ordinal) || sql.Contains("WHERE", StringComparison.Ordinal) || sql.Contains("LIMIT", StringComparison.Ordinal) || !sql.StartsWith("SELECT", StringComparison.Ordinal))
            {
                return result;
            }

            Interlocked.Increment(ref sql.Contains("FROM \"Movies\"", StringComparison.Ordinal) ? ref _movies : ref _series);
            if (Interlocked.Exchange(ref _fail, 0) == 1)
            {
                throw new InvalidOperationException("The read failed.");
            }

            if (Interlocked.Exchange(ref _hold, 0) == 1)
            {
                _held.TrySetResult();
                await _release.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
            }

            return result;
        }
    }
}
