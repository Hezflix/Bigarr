using System.Text.Json;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Domain.Movies;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Bigarr.Api.Features.Library;

/// <summary>
/// The titles of the library, folded for <see cref="LibraryTitleQuery"/> and kept in memory: parsing and folding them all is
/// most of the work of a search, and the palette searches on every keystroke. Films and series are kept apart, each read by
/// the first search that needs it.
/// <para>
/// SQLite itself says when the copy may be out of date: <c>PRAGMA data_version</c> moves on every commit made through another
/// connection, whoever made it and however, another process included. While it stands still nothing was written. Once it has
/// moved the next search reads the rows again, and folds only those that differ. An import that nobody searches during costs
/// nothing.
/// </para>
/// </summary>
public sealed class LibraryTitleSnapshot(IServiceScopeFactory scopes) : IDisposable
{
    private const int LargeLibrary = 1000;

    private readonly Lock _gate = new();
    private readonly Shelf _movies = new(LibraryItemKind.Movie);
    private readonly Shelf _series = new(LibraryItemKind.Series);

    // Only ever asked for its data version: the pragma does not count what its own connection writes, and two connections
    // do not count alike. So one connection, out of the pool, kept open.
    private SqliteConnection? _watch;

    /// <summary>The titles as committed when this is called, or later.</summary>
    public async Task<FoldedTitles[]> GetAsync(LibraryItemKind kind, CancellationToken ct)
    {
        // Searches share the read: one that is given up (the next keystroke) stops waiting, and the read goes on.
        var titles = await Current(kind == LibraryItemKind.Movie ? _movies : _series).WaitAsync(ct);
        return titles.Folded;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _watch?.Dispose();
            _watch = null;
        }
    }

    private Task<Titles> Current(Shelf shelf)
    {
        lock (_gate)
        {
            // The version is taken before the read starts: a write committed meanwhile moves it on, and the next search reads again.
            var version = DataVersion();
            if (shelf.Reading is not { } reading || shelf.Version != version || reading.IsFaulted || reading.IsCanceled)
            {
                reading = Task.Run(() => Read(shelf), CancellationToken.None);
                (shelf.Version, shelf.Reading) = (version, reading);
            }

            return reading;
        }
    }

    private long DataVersion()
    {
        if (_watch is null)
        {
            var connection = new SqliteConnection(new SqliteConnectionStringBuilder(ConnectionString()) { Pooling = false }.ToString());
            connection.Open();
            _watch = connection;
        }

        using var command = _watch.CreateCommand();
        command.CommandText = "PRAGMA data_version";
        return (long)command.ExecuteScalar()!;
    }

    private Titles Read(Shelf shelf)
    {
        // Every row is read again, but one that has not changed keeps its folded titles: a write rarely touches more than a few.
        var last = shelf.LastRead;
        var known = last?.Rows.Index().ToDictionary(r => r.Item.Id, r => (Row: r.Item, Folded: last.Folded[r.Index])) ?? [];

        // Plain SQL on the connection: this runs after any commit, and Entity Framework would have two more queries to compile
        // for the first search. The alternative titles come as stored: their JSON is only parsed for a row that changed.
        using var connection = new SqliteConnection(ConnectionString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = shelf.Kind == LibraryItemKind.Movie
            ? """SELECT "Id", "Title", "OriginalTitle", "Year", "AlternativeTitles" FROM "Movies" """
            : """SELECT "Id", "Title", "OriginalTitle", "Year", "AlternativeTitles" FROM "Series" """;

        var rows = new List<TitleRow>(known.Count);
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                rows.Add(new TitleRow(reader.GetInt32(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2), reader.IsDBNull(3) ? null : reader.GetInt32(3), reader.GetString(4)));
            }
        }

        var folded = new FoldedTitles[rows.Count];
        void Fold(int i)
        {
            var row = rows[i];
            folded[i] = known.TryGetValue(row.Id, out var before) && before.Row == row
                ? before.Folded
                : new FoldedTitles(new LibraryTitleRow(shelf.Kind, row.Id, row.Title, row.Year, OtherTitles(row)));
        }

        // The first search has the whole library to fold: a large one on every core, a small one is done before they have started.
        if (rows.Count >= LargeLibrary)
        {
            Parallel.For(0, rows.Count, Fold);
        }
        else
        {
            for (var i = 0; i < rows.Count; i++)
            {
                Fold(i);
            }
        }

        // Only a base to compare with: whichever read ends last, its rows are checked against the database next time.
        return shelf.LastRead = new Titles([.. rows], folded);
    }

    private string ConnectionString()
    {
        using var scope = scopes.CreateScope();
        return scope.ServiceProvider.GetRequiredService<BigarrDbContext>().Database.GetConnectionString()!;
    }

    /// <summary>
    /// What a film or series is also called: its original title (a Radarr or Sonarr import brings none among the alternative
    /// ones) then the alternative titles, each once.
    /// </summary>
    private static List<string> OtherTitles(TitleRow row)
    {
        var alternatives = JsonSerializer.Deserialize<List<AlternativeTitle>>(row.AlternativeTitles, JsonConversion.Options)!;
        return [.. new[] { row.OriginalTitle }.Concat(alternatives.Select(a => a.Title)).OfType<string>().Where(t => !string.IsNullOrWhiteSpace(t)).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    private sealed record TitleRow(int Id, string Title, string? OriginalTitle, int? Year, string AlternativeTitles);

    /// <summary>What was read, and the same rows folded, in the same order.</summary>
    private sealed record Titles(TitleRow[] Rows, FoldedTitles[] Folded);

    private sealed class Shelf(LibraryItemKind kind)
    {
        private volatile Titles? _lastRead;

        public LibraryItemKind Kind { get; } = kind;

        public long Version { get; set; }

        public Task<Titles>? Reading { get; set; }

        public Titles? LastRead
        {
            get => _lastRead;
            set => _lastRead = value;
        }
    }
}
