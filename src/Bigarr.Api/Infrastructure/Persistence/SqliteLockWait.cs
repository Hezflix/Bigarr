using System.Data.Common;
using System.Runtime.InteropServices;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Bigarr.Api.Infrastructure.Persistence;

/// <summary>
/// SQLite takes one writer at a time. Left alone, Microsoft.Data.Sqlite sleeps 150 ms whenever it finds the lock taken, for
/// a lock usually held a few milliseconds. This handler looks again after 1, 2, 3 then at most 10 ms, for about a second;
/// past it the driver's own retry takes over, so a write still gives up at the command timeout. Not SQLite's busy timeout:
/// it slows down to one look every 100 ms, and a write could miss its turn for a second behind a job that saves in a loop.
/// </summary>
public sealed class SqliteLockWait : DbConnectionInterceptor
{
    private const int LongestSleep = 10;
    private const int Looks = 100;

    // SQLite keeps only the pointer: the field keeps the delegate alive as long as the process.
    private static readonly BusyHandler Handler = Wait;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int BusyHandler(nint state, int count);

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData) => Apply(connection);

    public override Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        Apply(connection);
        return Task.CompletedTask;
    }

    private static void Apply(DbConnection connection)
    {
        if (connection is not SqliteConnection { Handle: { } handle })
        {
            return;
        }

        try
        {
            _ = SetBusyHandler(handle.DangerousGetHandle(), Handler, 0);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // A SQLite library without it: the driver's own wait is slower, but the database opens.
        }
    }

    /// <summary>Called by SQLite with the number of looks so far; 0 gives the "busy" answer to the driver.</summary>
    private static int Wait(nint state, int count)
    {
        if (count >= Looks)
        {
            return 0;
        }

        Thread.Sleep(Math.Min(count + 1, LongestSleep));
        return 1;
    }

    // The library Microsoft.Data.Sqlite loads, whose managed bindings leave this function out.
    [DllImport("e_sqlite3", EntryPoint = "sqlite3_busy_handler", CallingConvention = CallingConvention.Cdecl)]
    private static extern int SetBusyHandler(nint db, BusyHandler handler, nint state);
}
