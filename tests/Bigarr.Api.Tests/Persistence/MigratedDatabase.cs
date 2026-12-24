using Bigarr.Api.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Bigarr.Api.Tests.Persistence;

/// <summary>
/// An empty database with the real migrations applied, built once per test run and written out as a file wherever a test
/// needs one: running every migration again for each test costs far more than copying the result.
/// </summary>
internal static class MigratedDatabase
{
    private static readonly Lazy<byte[]> Content = new(Build);

    public static void WriteTo(string path) => File.WriteAllBytes(path, Content.Value);

    private static byte[] Build()
    {
        var path = Path.Combine(Path.GetTempPath(), $"bigarr-test-template-{Guid.NewGuid():N}.db");
        try
        {
            // Not pooled, so the file is complete and closed once the context is disposed.
            var connectionString = new SqliteConnectionStringBuilder { DataSource = path, ForeignKeys = true, Pooling = false }.ToString();
            using (var db = new BigarrDbContext(new DbContextOptionsBuilder<BigarrDbContext>().UseSqlite(connectionString).Options))
            {
                db.Database.Migrate();
                // EF Core creates the file in WAL mode: back to a single file, without -wal and -shm next to it.
                db.Database.ExecuteSqlRaw("PRAGMA journal_mode=DELETE;");
            }

            return File.ReadAllBytes(path);
        }
        finally
        {
            foreach (var suffix in new[] { "", "-wal", "-shm" })
            {
                File.Delete(path + suffix);
            }
        }
    }
}
