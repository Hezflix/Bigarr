using Microsoft.Data.Sqlite;

namespace Bigarr.Api.Infrastructure.Persistence;

/// <summary>
/// The migrations start at one baseline that creates the whole schema. It carries the id of the last migration it
/// replaced, so a database that ran the old chain to its end already lists it and skips it. A database that stopped
/// earlier in the old chain cannot be brought forward any more: its steps are gone, and the baseline would try to
/// create tables that exist. This class tells such a database apart, so the start and the restore can refuse it with
/// the way out instead of failing on a table.
/// </summary>
public static class SchemaBaseline
{
    /// <summary>The id of the baseline migration: the last migration of the chain it replaced.</summary>
    public const string MigrationId = "20261203090807_HeldReleaseInfoUrl";

    /// <summary>The first release whose databases are at the baseline.</summary>
    public const string FirstVersion = "0.48.6";

    public static string TooOldMessage(string what) =>
        $"{what} was last opened by a Bigarr older than {FirstVersion}. Start Bigarr {FirstVersion} on it once, then come back to this version.";

    /// <summary>True when the file is a database with migrations applied, but not up to the baseline. A missing file and a database without migrations are new.</summary>
    public static bool Predates(string databasePath)
    {
        if (!File.Exists(databasePath))
        {
            return false;
        }

        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString();
        using var connection = new SqliteConnection(connectionString);
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = '__EFMigrationsHistory'";
        if ((long)command.ExecuteScalar()! == 0)
        {
            return false;
        }

        command.CommandText = "SELECT COUNT(*), COALESCE(SUM(\"MigrationId\" = $id), 0) FROM \"__EFMigrationsHistory\"";
        command.Parameters.AddWithValue("$id", MigrationId);
        using var reader = command.ExecuteReader();
        reader.Read();
        return reader.GetInt64(0) > 0 && reader.GetInt64(1) == 0;
    }
}
