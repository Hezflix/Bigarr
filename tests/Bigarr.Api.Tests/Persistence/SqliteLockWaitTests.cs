using System.Diagnostics;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Api.Tests.Auth;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Bigarr.Api.Tests.Persistence;

/// <summary>Two connections that write at the same time wait for each other in milliseconds, and still give up at the command timeout.</summary>
public sealed class SqliteLockWaitTests(BigarrApiFactory factory) : IClassFixture<BigarrApiFactory>
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_write_that_finds_the_lock_taken_does_not_sleep_the_drivers_150_ms(bool async)
    {
        using var holding = factory.Services.CreateScope();
        var first = holding.ServiceProvider.GetRequiredService<BigarrDbContext>();
        var shortest = TimeSpan.MaxValue;
        for (var i = 0; i < 10; i++)
        {
            using var waiting = factory.Services.CreateScope();
            var second = waiting.ServiceProvider.GetRequiredService<BigarrDbContext>();
            await using var held = await first.Database.BeginTransactionAsync();
            var write = Task.Run(async () =>
            {
                var watch = Stopwatch.StartNew();
                await using var transaction = async ? await second.Database.BeginTransactionAsync() : second.Database.BeginTransaction();
                return watch.Elapsed;
            });
            await Task.Delay(30);
            Assert.False(write.IsCompleted);
            await held.CommitAsync();
            var waited = await write;
            shortest = waited < shortest ? waited : shortest;
        }

        // The driver's sleep makes every one of them 150 ms or more; a loaded machine only some.
        Assert.InRange(shortest.TotalMilliseconds, 0, 140);
    }

    [Fact]
    public async Task A_write_goes_through_once_the_other_writer_has_committed()
    {
        using var holding = factory.Services.CreateScope();
        using var waiting = factory.Services.CreateScope();
        var first = holding.ServiceProvider.GetRequiredService<BigarrDbContext>();
        var second = waiting.ServiceProvider.GetRequiredService<BigarrDbContext>();

        // Longer than the handler looks: it gives up, the driver's retry gets the lock.
        await using var held = await first.Database.BeginTransactionAsync();
        var write = Task.Run(async () =>
        {
            await using var transaction = await second.Database.BeginTransactionAsync();
            await transaction.CommitAsync();
        });
        await Task.Delay(1500);
        Assert.False(write.IsCompleted);

        await held.CommitAsync();
        await write.WaitAsync(TimeSpan.FromSeconds(20));
    }

    [Fact]
    public async Task A_write_that_never_gets_the_lock_fails_at_the_command_timeout()
    {
        using var holding = factory.Services.CreateScope();
        using var waiting = factory.Services.CreateScope();
        var first = holding.ServiceProvider.GetRequiredService<BigarrDbContext>();
        var second = waiting.ServiceProvider.GetRequiredService<BigarrDbContext>();
        second.Database.SetCommandTimeout(2);

        await using var held = await first.Database.BeginTransactionAsync();
        var watch = Stopwatch.StartNew();
        var error = await Assert.ThrowsAsync<SqliteException>(() => Task.Run(() => second.MovieExclusions.ExecuteDeleteAsync()));
        Assert.Equal(5, error.SqliteErrorCode);
        Assert.InRange(watch.Elapsed.TotalSeconds, 1.5, 15);
    }
}
