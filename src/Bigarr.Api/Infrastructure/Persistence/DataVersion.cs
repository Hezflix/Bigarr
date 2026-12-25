using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Bigarr.Api.Infrastructure.Persistence;

/// <summary>
/// Tells whether anything was committed to the database since an answer was built, so that the answer can be given again.
/// SQLite keeps the count: <c>PRAGMA data_version</c>, read on a connection that never writes, changes with every commit
/// of any other connection, other processes included, and with nothing else that matters here (a rollback leaves it as it
/// is, a checkpoint may move it for nothing). So no write has to say what it makes out of date.
/// </summary>
public sealed class DataVersion(IOptions<BigarrOptions> options, ILogger<DataVersion> logger) : IDisposable
{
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
    /// Saves <paramref name="write"/> without a new version, for a frequent write to tables no kept answer reads: the
    /// position of a stream every few seconds, the last use of an API key, the last run of a task. Any commit of someone
    /// else in the meantime still counts. That is what the writing connection's own <c>data_version</c> is read for: it
    /// ignores the connection's own commits and no other.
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
            var others = Pragma(connection);
            var before = Current();
            await write();
            lock (_lock)
            {
                var version = _version;
                if (Read() && before == version && Pragma(connection) == others)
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

    private static long Pragma(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA data_version";
        return (long)command.ExecuteScalar()!;
    }
}
