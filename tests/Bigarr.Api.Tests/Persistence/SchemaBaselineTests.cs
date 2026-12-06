using System.IO.Compression;
using System.Net;
using Bigarr.Api.Features.Server.Backup;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Api.Tests.Auth;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using static Bigarr.Api.Tests.Import.ImportTestHelpers;

namespace Bigarr.Api.Tests.Persistence;

/// <summary>
/// One baseline migration replaced the 61 that came before it and kept the id of the last one. A database that ran
/// them all skips the baseline; one that stopped earlier is refused, at the start and at the restore, with the way out.
/// </summary>
public sealed class SchemaBaselineTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("bigarr-baseline-").FullName;

    [Fact]
    public void A_new_database_lists_the_baseline_under_the_id_of_the_last_migration_it_replaced()
    {
        using var database = new SqliteTestDatabase();
        using var db = database.CreateContext();

        Assert.Equal([SchemaBaseline.MigrationId], db.Database.GetAppliedMigrations());
        Assert.Empty(db.Database.GetPendingMigrations());
    }

    [Fact]
    public void The_baseline_keeps_the_id_that_existing_databases_already_list()
    {
        // Written out, not read from SchemaBaseline: renaming the id there and in the migration together would pass
        // every other test, and every existing database would then run the baseline on tables it already has.
        Assert.Equal("20261203090807_HeldReleaseInfoUrl", SchemaBaseline.MigrationId);
        using var database = new SqliteTestDatabase();
        using var db = database.CreateContext();
        Assert.Equal(["20261203090807_HeldReleaseInfoUrl"], db.Database.GetMigrations());
    }

    [Fact]
    public void A_database_that_ran_the_old_migrations_to_the_end_has_nothing_left_to_apply()
    {
        var path = WithHistory("20260908134403_InitialSchema", "20261201113737_NotificationMedia", SchemaBaseline.MigrationId);

        Assert.False(SchemaBaseline.Predates(path));
        using var db = new BigarrDbContext(new DbContextOptionsBuilder<BigarrDbContext>().UseSqlite($"Data Source={path};Pooling=False").Options);
        Assert.Empty(db.Database.GetPendingMigrations());
    }

    [Fact]
    public void Only_a_database_that_stopped_before_the_baseline_predates_it()
    {
        Assert.True(SchemaBaseline.Predates(WithHistory("20260908134403_InitialSchema", "20261201113737_NotificationMedia")));
        Assert.False(SchemaBaseline.Predates(WithHistory()));
        Assert.False(SchemaBaseline.Predates(Path.Combine(_directory, "missing.db")));

        var empty = Path.Combine(_directory, "empty.db");
        Execute(empty, "CREATE TABLE \"Other\" (\"Id\" INTEGER)");
        Assert.False(SchemaBaseline.Predates(empty));
    }

    [Fact]
    public void Bigarr_does_not_start_on_a_database_older_than_the_baseline_and_says_which_version_to_run_first()
    {
        var config = Path.Combine(_directory, "config");
        Directory.CreateDirectory(config);
        File.Move(WithHistory("20260908134403_InitialSchema"), Path.Combine(config, "bigarr.db"));

        using var factory = new ConfiguredBigarrApiFactory(config, null, deleteOnDispose: false);
        var failure = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());

        Assert.Contains(SchemaBaseline.FirstVersion, failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_backup_older_than_the_baseline_is_refused_instead_of_staged()
    {
        var config = Path.Combine(_directory, "config");
        await using var factory = new ConfiguredBigarrApiFactory(config, null, deleteOnDispose: false);
        var client = await ClientAsync(factory);

        const string name = "bigarr_backup_v0.40.0_2026.11.01_10.00.00.zip";
        var backups = Path.Combine(config, "backups");
        Directory.CreateDirectory(backups);
        using (var zip = ZipFile.Open(Path.Combine(backups, name), ZipArchiveMode.Create))
        {
            zip.CreateEntryFromFile(WithHistory("20260908134403_InitialSchema"), BackupService.DatabaseEntry);
        }

        var restore = await client.PostAsync($"/api/v1/system/backup/{name}/restore", null);

        Assert.Equal(HttpStatusCode.BadRequest, restore.StatusCode);
        Assert.Contains(SchemaBaseline.FirstVersion, await restore.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(config, "bigarr.db" + BackupService.StagedRestoreSuffix)));
    }

    /// <summary>A database file whose migration history holds exactly these ids, as EF writes it.</summary>
    private string WithHistory(params string[] ids)
    {
        var path = Path.Combine(_directory, $"{Guid.NewGuid():N}.db");
        Execute(path, "CREATE TABLE \"__EFMigrationsHistory\" (\"MigrationId\" TEXT NOT NULL CONSTRAINT \"PK___EFMigrationsHistory\" PRIMARY KEY, \"ProductVersion\" TEXT NOT NULL)");
        foreach (var id in ids)
        {
            Execute(path, $"INSERT INTO \"__EFMigrationsHistory\" VALUES ('{id}', '10.0.14')");
        }

        return path;
    }

    private static void Execute(string path, string sql)
    {
        using var connection = new SqliteConnection($"Data Source={path};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
