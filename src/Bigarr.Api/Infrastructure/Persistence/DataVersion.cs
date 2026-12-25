using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SQLitePCL;

namespace Bigarr.Api.Infrastructure.Persistence;

/// <summary>
/// Tells whether anything was committed to the database since an answer was built, so that the answer can be given again.
/// SQLite keeps the count: <c>PRAGMA data_version</c>, read on a connection that never writes, changes with every commit
/// of any other connection, other processes included, and with nothing else that matters here (a rollback leaves it as it
/// is, a checkpoint may move it for nothing). So no write has to say what it makes out of date.
/// </summary>
public sealed class DataVersion(IOptions<BigarrOptions> options, ILogger<DataVersion> logger) : IDisposable
{
    /// <summary>The only tables whose writes may be left out of the version. No answer kept in memory may read one: a test checks it.</summary>
    public static readonly IReadOnlyList<string> Apart = ["PlaybackSessions", "ApiKeys", "ScheduledJobs"];

    private readonly Lock _lock = new();
    private SqliteConnection? _connection;
    private long _seen;
    private long _version;
    private bool _disposed;

    /// <summary>
    /// The same number twice: nothing was committed in between, <see cref="WriteApartAsync"/> aside. Null when SQLite
    /// cannot say, and then nothing may be reused.
    /// </summary>
    public long? Current()
    {
        lock (_lock)
        {
            return Read() ? _version : null;
        }
    }

    /// <summary>
    /// Saves <paramref name="write"/> without a new version when all it writes is in <see cref="Apart"/>: the position of
    /// a stream every few seconds, the last use of an API key, the last run of a task. SQLite names every table a
    /// statement can write, cascades and triggers included, so a write that does more counts like any other, whatever
    /// the caller believes. Any commit of someone else in the meantime counts too. That is what the writing connection's
    /// own <c>data_version</c> is read for: it ignores the connection's own commits and no other.
    /// </summary>
    public async Task WriteApartAsync(DbContext db, Func<Task> write, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(write);

        // Held open so that both reads are on the connection that writes. In this order: a commit of someone else
        // anywhere between the first line and the last is seen by the writing connection.
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            var connection = (SqliteConnection)db.Database.GetDbConnection();

            // What an open transaction has already written is not known here.
            var apart = raw.sqlite3_get_autocommit(connection.Handle) != 0;
            var others = Pragma(connection);
            var before = Current();
            raw.sqlite3_set_authorizer(connection.Handle, (_, action, table, _, _, _) =>
            {
                apart &= StaysApart(action, table);
                return raw.SQLITE_OK;
            }, null);
            try
            {
                await write();
            }
            finally
            {
                // The connection goes back to the pool.
                raw.sqlite3_set_authorizer(connection.Handle, (strdelegate_authorizer?)null, null);
            }

            lock (_lock)
            {
                var version = _version;
                if (Read() && apart && before == version && Pragma(connection) == others)
                {
                    _version = version;
                }
            }
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _disposed = true;
            _connection?.Dispose();
            _connection = null;
        }
    }

    /// <summary>Under the lock. A new connection counts from its own start, so it is always a new version.</summary>
    private bool Read()
    {
        if (_disposed)
        {
            return false;
        }

        try
        {
            if (_connection is null)
            {
                // Not pooled: the pool would hand the connection to a writer, whose own commits it does not count.
                _connection = new SqliteConnection(new SqliteConnectionStringBuilder
                {
                    DataSource = options.Value.DatabasePath,
                    Mode = SqliteOpenMode.ReadWrite,
                    Pooling = false,
                    DefaultTimeout = 1,
                }.ToString());
                _connection.Open();
                _seen = Pragma(_connection);
                _version++;
                return true;
            }

            var now = Pragma(_connection);
            if (now != _seen)
            {
                _seen = now;
                _version++;
            }

            return true;
        }
        catch (SqliteException ex)
        {
            logger.LogWarning("SQLite could not say whether the data changed, so nothing is reused: {Error}", ex.Message);
            _connection?.Dispose();
            _connection = null;
            return false;
        }
    }

    /// <summary>Asked for each thing a statement can do, when it is prepared. Whatever is not known to be harmless is not.</summary>
    private static bool StaysApart(int action, string? table) => action switch
    {
        raw.SQLITE_INSERT or raw.SQLITE_UPDATE or raw.SQLITE_DELETE => Apart.Contains(table, StringComparer.OrdinalIgnoreCase),
        raw.SQLITE_READ or raw.SQLITE_SELECT or raw.SQLITE_FUNCTION or raw.SQLITE_RECURSIVE or raw.SQLITE_TRANSACTION or raw.SQLITE_SAVEPOINT => true,
        _ => false,
    };

    private static long Pragma(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA data_version";
        return (long)command.ExecuteScalar()!;
    }
}
