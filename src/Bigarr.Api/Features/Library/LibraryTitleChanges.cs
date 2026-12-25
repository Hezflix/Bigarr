using System.Data.Common;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Bigarr.Domain.Movies;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Bigarr.Api.Features.Library;

/// <summary>
/// Counts the committed writes that may change a title of the library, so <see cref="LibraryTitleSnapshot"/> knows when its
/// copy is out of date. It reads the SQL Entity Framework sends rather than being told by the services: a save, an
/// ExecuteUpdate, an ExecuteDelete and raw SQL all come through here, and a new one cannot be forgotten. When in doubt it counts.
/// <para>
/// The count moves only after the commit. Before, a snapshot read in between would hold the old titles under the new count.
/// Raw SQL that writes and returns rows (FromSql, SqlQuery) is the one form not followed; nothing uses it.
/// </para>
/// </summary>
public sealed partial class LibraryTitleChanges : DbCommandInterceptor, ISaveChangesInterceptor, IDbTransactionInterceptor
{
    // Written but not committed yet, by transaction; by context for a save that needs none (a single statement).
    // Weak keys: a transaction disposed without a commit raises no event, and takes its entry with it.
    private readonly ConditionalWeakTable<object, Written> _uncommitted = new();

    private long _movies;
    private long _series;

    public long Version(LibraryItemKind kind) => kind == LibraryItemKind.Movie ? Volatile.Read(ref _movies) : Volatile.Read(ref _series);

    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Executing(command, eventData);
        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Executing(command, eventData);
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        Executing(command, eventData);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Executing(command, eventData);
        return ValueTask.FromResult(result);
    }

    public override int NonQueryExecuted(DbCommand command, CommandExecutedEventData eventData, int result)
    {
        Executed(command, eventData);
        return result;
    }

    public override ValueTask<int> NonQueryExecutedAsync(DbCommand command, CommandExecutedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        Executed(command, eventData);
        return ValueTask.FromResult(result);
    }

    // A failed or cancelled command, save or commit may still have written: it counts too.
    public override void CommandFailed(DbCommand command, CommandErrorEventData eventData) => Executed(command, eventData);

    public override Task CommandFailedAsync(DbCommand command, CommandErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        Executed(command, eventData);
        return Task.CompletedTask;
    }

    public override void CommandCanceled(DbCommand command, CommandEndEventData eventData) => Executed(command, eventData);

    public override Task CommandCanceledAsync(DbCommand command, CommandEndEventData eventData, CancellationToken cancellationToken = default)
    {
        Executed(command, eventData);
        return Task.CompletedTask;
    }

    public int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        Committed(eventData.Context);
        return result;
    }

    public ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        Committed(eventData.Context);
        return ValueTask.FromResult(result);
    }

    public void SaveChangesFailed(DbContextErrorEventData eventData) => Committed(eventData.Context);

    public Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        Committed(eventData.Context);
        return Task.CompletedTask;
    }

    public void SaveChangesCanceled(DbContextEventData eventData) => Committed(eventData.Context);

    public Task SaveChangesCanceledAsync(DbContextEventData eventData, CancellationToken cancellationToken = default)
    {
        Committed(eventData.Context);
        return Task.CompletedTask;
    }

    public void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData) => Committed(transaction);

    public Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        Committed(transaction);
        return Task.CompletedTask;
    }

    // The entry stays: a commit refused because the database is busy can be tried again.
    public void TransactionFailed(DbTransaction transaction, TransactionErrorEventData eventData) => Committed(transaction, forget: false);

    public Task TransactionFailedAsync(DbTransaction transaction, TransactionErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        Committed(transaction, forget: false);
        return Task.CompletedTask;
    }

    private void Executing(DbCommand command, CommandEventData eventData)
    {
        if (eventData.CommandSource == CommandSource.LinqQuery)
        {
            return;
        }

        object? commit = command.Transaction;
        commit ??= eventData.CommandSource == CommandSource.SaveChanges ? eventData.Context : null;
        if (commit is not null && TitlesWritten(command.CommandText) is var (movies, series) && (movies || series))
        {
            var written = _uncommitted.GetValue(commit, static _ => new Written());
            written.Movies |= movies;
            written.Series |= series;
        }
    }

    /// <summary>A statement outside any transaction is its own commit. Those of a save are left to the end of the save.</summary>
    private void Executed(DbCommand command, CommandEventData eventData)
    {
        if (command.Transaction is null && eventData.CommandSource is not (CommandSource.LinqQuery or CommandSource.SaveChanges))
        {
            var (movies, series) = TitlesWritten(command.CommandText);
            Count(movies, series);
        }
    }

    private void Committed(object? commit, bool forget = true)
    {
        if (commit is not null && _uncommitted.TryGetValue(commit, out var written))
        {
            if (forget)
            {
                _uncommitted.Remove(commit);
            }

            Count(written.Movies, written.Series);
        }
    }

    private void Count(bool movies, bool series)
    {
        if (movies)
        {
            Interlocked.Increment(ref _movies);
        }

        if (series)
        {
            Interlocked.Increment(ref _series);
        }
    }

    /// <summary>Whether a statement may add, change or remove titles of films, of series: it names the table, and a title column or more than an update.</summary>
    public static (bool Movies, bool Series) TitlesWritten(string sql)
    {
        // Nearly every write is about something else: the plain search rules it out before the patterns.
        var movies = sql.Contains("Movies", StringComparison.OrdinalIgnoreCase) && MoviesTable().IsMatch(sql);
        var series = sql.Contains("Series", StringComparison.OrdinalIgnoreCase) && SeriesTable().IsMatch(sql);
        return (movies || series) && TitleWrite().IsMatch(sql) ? (movies, series) : default;
    }

    [GeneratedRegex(@"\bMovies\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MoviesTable();

    [GeneratedRegex(@"\bSeries\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SeriesTable();

    // The columns LibraryTitleSnapshot reads; films and series name them alike.
    [GeneratedRegex(
        $@"\b(INSERT|REPLACE|DELETE|DROP|ALTER|{nameof(Movie.Title)}|{nameof(Movie.OriginalTitle)}|{nameof(Movie.Year)}|{nameof(Movie.AlternativeTitles)})\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TitleWrite();

    private sealed class Written
    {
        public bool Movies { get; set; }

        public bool Series { get; set; }
    }
}
