using System.Text.Json;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Domain.Movies;
using Microsoft.EntityFrameworkCore;

namespace Bigarr.Api.Features.Library;

/// <summary>
/// The titles of the library, folded for <see cref="LibraryTitleQuery"/> and kept in memory: reading and folding them all is
/// most of the work of a search, and the palette searches on every keystroke. Films and series are kept apart, each read by
/// the first search that needs it, and read again by the first search after <see cref="LibraryTitleChanges"/> counted a
/// write: an import that nobody searches during costs nothing.
/// </summary>
public sealed class LibraryTitleSnapshot(IServiceScopeFactory scopes, LibraryTitleChanges changes)
{
    private readonly Lock _gate = new();
    private readonly Shelf _movies = new(LibraryItemKind.Movie);
    private readonly Shelf _series = new(LibraryItemKind.Series);

    /// <summary>The titles as committed when this is called, or later.</summary>
    public async Task<FoldedTitles[]> GetAsync(LibraryItemKind kind, CancellationToken ct)
    {
        // Searches share the read: one that is given up (the next keystroke) stops waiting, and the read goes on.
        var titles = await Current(kind == LibraryItemKind.Movie ? _movies : _series).WaitAsync(ct);
        return titles.Folded;
    }

    private Task<Titles> Current(Shelf shelf)
    {
        lock (_gate)
        {
            // The version is taken before the read starts: a write committed meanwhile moves it on, and the next search reads again.
            var version = changes.Version(shelf.Kind);
            if (shelf.Reading is not { } reading || shelf.Version != version || reading.IsFaulted || reading.IsCanceled)
            {
                reading = Task.Run(() => ReadAsync(shelf), CancellationToken.None);
                (shelf.Version, shelf.Reading) = (version, reading);
            }

            return reading;
        }
    }

    private async Task<Titles> ReadAsync(Shelf shelf)
    {
        // Every row is read again, but one that has not changed keeps its folded titles: a write rarely touches more than a few.
        var known = shelf.LastRead is { } last ? last.Rows.Index().ToDictionary(r => r.Item.Id, r => (Row: r.Item, Folded: last.Folded[r.Index])) : [];

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BigarrDbContext>();

        // SQL rather than the entities, for the alternative titles as stored: their JSON is only parsed for a row that changed.
        var query = shelf.Kind == LibraryItemKind.Movie
            ? db.Database.SqlQuery<TitleRow>($"""SELECT "Id", "Title", "OriginalTitle", "Year", "AlternativeTitles" FROM "Movies" """)
            : db.Database.SqlQuery<TitleRow>($"""SELECT "Id", "Title", "OriginalTitle", "Year", "AlternativeTitles" FROM "Series" """);

        var rows = new List<TitleRow>(known.Count);
        var folded = new List<FoldedTitles>(known.Count);
        await foreach (var row in query.AsAsyncEnumerable())
        {
            var same = known.TryGetValue(row.Id, out var before) && before.Row == row;
            rows.Add(same ? before.Row : row);
            folded.Add(same ? before.Folded : new FoldedTitles(new LibraryTitleRow(shelf.Kind, row.Id, row.Title, row.Year, OtherTitles(row))));
        }

        // Only a base to compare with: whichever read ends last, its rows are checked against the database next time.
        return shelf.LastRead = new Titles([.. rows], [.. folded]);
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
