using Bigarr.Api.Features.Server.Tasks;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Api.Tests.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Bigarr.Api.Tests.Server;

/// <summary>A long job (a series refresh over a whole library) runs in its own lane: the short ones keep their cadence.</summary>
public sealed class SchedulerLaneTests : IDisposable
{
    private readonly SqliteTestDatabase _database = new();

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task A_short_job_runs_while_a_long_one_is_still_running()
    {
        var gate = new TaskCompletionSource();
        var longStarted = new TaskCompletionSource();
        var shortRan = new TaskCompletionSource();
        var services = new ServiceCollection();
        services.AddScoped<BigarrDbContext>(_ => _database.CreateContext());
        services.AddScoped<IScheduledJob>(_ => new Job("aLong", lane: true, () =>
        {
            longStarted.TrySetResult();
            return gate.Task;
        }, TimeSpan.Zero));
        services.AddScoped<IScheduledJob>(_ => new Job("bShort", lane: false, () =>
        {
            shortRan.TrySetResult();
            return Task.CompletedTask;
        }, TimeSpan.FromSeconds(1)));
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        await using var provider = services.BuildServiceProvider();

        var options = Options.Create(new SchedulerOptions { Enabled = true });
        var state = new SchedulerState();
        var signal = new SchedulerSignal();
        var runner = new TaskRunner(provider.GetRequiredService<IServiceScopeFactory>(), state, signal, options, TimeProvider.System, NullLogger<TaskRunner>.Instance);
        var scheduler = new SchedulerRunner(runner, signal, options, TimeProvider.System, NullLogger<SchedulerRunner>.Instance);

        await scheduler.StartAsync(CancellationToken.None);
        try
        {
            // The long job is due first and blocks on its gate; the short one, due a second later, still runs.
            Assert.Same(longStarted.Task, await Task.WhenAny(longStarted.Task, Task.Delay(TimeSpan.FromSeconds(20))));
            Assert.Same(shortRan.Task, await Task.WhenAny(shortRan.Task, Task.Delay(TimeSpan.FromSeconds(20))));
            Assert.True(state.IsRunning("aLong"), "the long job is still in its lane");
        }
        finally
        {
            gate.TrySetResult();
            await scheduler.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task Stopping_the_app_waits_for_a_job_in_its_lane()
    {
        var started = new TaskCompletionSource();
        var ended = false;
        var (scheduler, _, provider) = Create(new Job("aLong", lane: true, async () =>
        {
            started.TrySetResult();
            await Task.Delay(700); // the row of a grab already sent: work that does not stop half-way
            ended = true;
        }, TimeSpan.Zero));
        await using var services = provider;

        await scheduler.StartAsync(CancellationToken.None);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(20));
        await scheduler.StopAsync(CancellationToken.None);

        Assert.True(ended);
    }

    [Fact]
    public async Task A_run_longer_than_its_interval_is_not_doubled_and_run_now_is_refused_meanwhile()
    {
        var gate = new TaskCompletionSource();
        var second = new TaskCompletionSource();
        var runs = 0;
        var (scheduler, runner, provider) = Create(new Job("aLong", lane: true, () =>
        {
            if (Interlocked.Increment(ref runs) > 1)
            {
                second.TrySetResult();
            }

            return gate.Task;
        }, TimeSpan.Zero, TimeSpan.FromMilliseconds(200)));
        await using var services = provider;

        await scheduler.StartAsync(CancellationToken.None);
        try
        {
            await Task.Delay(2500); // many intervals
            Assert.Equal(1, Volatile.Read(ref runs));
            Assert.Equal(409, (await runner.RunAsync("aLong", CancellationToken.None)).Failure!.StatusCode);

            gate.SetResult();
            await second.Task.WaitAsync(TimeSpan.FromSeconds(20)); // the next turn comes one interval after the end
            var task = Assert.Single(await runner.ListAsync(CancellationToken.None));
            Assert.True(task.LastDurationMs >= 0);
            Assert.True(task.LastSucceeded);
        }
        finally
        {
            gate.TrySetResult();
            await scheduler.StopAsync(CancellationToken.None);
        }
    }

    private (SchedulerRunner Scheduler, TaskRunner Runner, ServiceProvider Services) Create(Job job)
    {
        var services = new ServiceCollection();
        services.AddScoped<BigarrDbContext>(_ => _database.CreateContext());
        services.AddScoped<IScheduledJob>(_ => job);
        var provider = services.BuildServiceProvider();
        var options = Options.Create(new SchedulerOptions { Enabled = true });
        var signal = new SchedulerSignal();
        var runner = new TaskRunner(provider.GetRequiredService<IServiceScopeFactory>(), new SchedulerState(), signal, options, TimeProvider.System, NullLogger<TaskRunner>.Instance);
        return (new SchedulerRunner(runner, signal, options, TimeProvider.System, NullLogger<SchedulerRunner>.Instance), runner, provider);
    }

    private sealed class Job(string name, bool lane, Func<Task> work, TimeSpan initialDelay, TimeSpan? interval = null) : IScheduledJob
    {
        public string Name => name;

        public string DisplayName => name;

        public TimeSpan Interval => interval ?? TimeSpan.FromHours(1);

        public bool Enabled => true;

        public TimeSpan InitialDelay => initialDelay;

        public bool LongRunning => lane;

        public async Task<string?> RunAsync(CancellationToken ct)
        {
            await work();
            return null;
        }
    }
}
