using System.Net;
using System.Net.Http.Json;
using Bigarr.Api.Features.Search;
using Bigarr.Api.Features.Server.Logs;
using Bigarr.Api.Infrastructure;
using Bigarr.Api.Infrastructure.Logging;
using Bigarr.Api.Tests.Auth;
using Bigarr.Api.Tests.Metadata;
using Microsoft.Extensions.Options;
using static Bigarr.Api.Tests.Import.ImportTestHelpers;

namespace Bigarr.Api.Tests.Server;

/// <summary>The app log lands in daily files under the config folder; a task's runs read back what they logged.</summary>
public sealed class AppLogTests(BigarrApiFactory factory) : IClassFixture<BigarrApiFactory>
{
    [Fact]
    public async Task A_task_run_is_logged_under_its_task_and_read_back_by_run()
    {
        var client = await ClientAsync(factory);

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/v1/system/tasks/{RssSyncJob.JobName}/run", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/v1/system/tasks/{RssSyncJob.JobName}/run", null)).StatusCode);

        var runs = (await client.GetFromJsonAsync<List<TaskRunLogResponse>>($"/api/v1/system/tasks/{RssSyncJob.JobName}/logs", Json))!;
        Assert.True(runs.Count >= 2);
        Assert.NotEqual(runs[0].RunId, runs[1].RunId);
        Assert.True(runs[0].StartedAt >= runs[1].StartedAt, "newest run first");
        Assert.All(runs, run => Assert.All(run.Entries, e => Assert.Equal(run.RunId, e.RunId)));
        Assert.Contains(runs[0].Entries, e => e.Message.Contains($"Task {RssSyncJob.JobName} done", StringComparison.Ordinal));

        // The whole log has them too, filtered by task; what ran outside a task carries none.
        var page = (await client.GetFromJsonAsync<LogPageResponse>($"/api/v1/system/logs?task={RssSyncJob.JobName}", Json))!;
        Assert.NotEmpty(page.Entries);
        Assert.All(page.Entries, e => Assert.Equal(RssSyncJob.JobName, e.Task));

        var files = (await client.GetFromJsonAsync<List<AppLogFile>>("/api/v1/system/logs/files", Json))!;
        var today = files[0];
        var text = await client.GetStringAsync($"/api/v1/system/logs/files/{today.Name}");
        Assert.Contains($"[INF] ({RssSyncJob.JobName} ", text, StringComparison.Ordinal);

        // The level as the generated client sends it (camelCase), and as a person types it.
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/system/logs?level=information")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/system/logs?level=Warning")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/v1/system/logs?level=loud")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/v1/system/logs/files/..%2Fbigarr.db")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/v1/system/tasks/nope/logs")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateAnonymousClient().GetAsync("/api/v1/system/logs")).StatusCode);
    }

    [Fact]
    public void The_store_filters_pages_back_and_prunes_old_days()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"bigarr-logs-{Guid.NewGuid():N}");
        var time = new MutableTimeProvider(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        try
        {
            using (var store = new AppLogStore(Options.Create(new BigarrOptions { ConfigDirectory = directory }), time))
            {
                store.Write(Entry(store.Now, AppLogLevel.Information, "first day"));
                time.Advance(TimeSpan.FromDays(3));
                store.Write(Entry(store.Now, AppLogLevel.Warning, "disk almost full"));
                time.Advance(TimeSpan.FromMinutes(1));
                store.Write(Entry(store.Now, AppLogLevel.Debug, "noise"));
                time.Advance(TimeSpan.FromMinutes(1));
                store.Write(Entry(store.Now, AppLogLevel.Error, "import failed", task: "RssSync"));

                Assert.Equal(["import failed", "disk almost full", "first day"], store.Query(new AppLogQuery()).Entries.Select(e => e.Message));
                Assert.Equal(["import failed", "disk almost full"], store.Query(new AppLogQuery(AppLogLevel.Warning)).Entries.Select(e => e.Message));
                Assert.Equal(["disk almost full"], store.Query(new AppLogQuery(Search: "DISK")).Entries.Select(e => e.Message));
                Assert.Equal(["import failed"], store.Query(new AppLogQuery(Task: "RssSync")).Entries.Select(e => e.Message));

                // Paging back: a page of one says there is more, the next page starts before its last entry.
                var (first, more) = store.Query(new AppLogQuery(Limit: 1));
                Assert.True(more);
                var (second, _) = store.Query(new AppLogQuery(Before: first[^1].Time, Limit: 5));
                Assert.Equal(["disk almost full", "first day"], second.Select(e => e.Message));

                // A line cut by a crash is skipped, not fatal.
                File.AppendAllText(Path.Combine(store.Directory, store.Files()[0].Name), "{\"time\":\"2026-12-04T10:0\n");
                Assert.Equal(3, store.Query(new AppLogQuery()).Entries.Count);

                // A week later the first day's file goes when the new day's file opens.
                time.Advance(TimeSpan.FromDays(AppLogStore.RetentionDays));
                store.Write(Entry(store.Now, AppLogLevel.Information, "a week later"));
                Assert.DoesNotContain(store.Files(), f => f.Date == new DateOnly(2026, 12, 1));
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void A_day_keeps_its_latest_lines_within_its_size_cap()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"bigarr-logs-cap-{Guid.NewGuid():N}");
        var time = new MutableTimeProvider(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        try
        {
            using var store = new AppLogStore(Options.Create(new BigarrOptions { ConfigDirectory = directory }), time) { MaxBytesPerDay = 20_000 };
            for (var i = 0; i < 500; i++)
            {
                time.Advance(TimeSpan.FromSeconds(1));
                store.Write(Entry(store.Now, AppLogLevel.Information, $"line {i:D3} {new string('x', 100)}"));
            }

            // Two files for the day at most, the current one first, together under the cap.
            var files = store.Files();
            Assert.Equal(["bigarr-2026-12-01.log", "bigarr-2026-12-01.1.log"], files.Select(f => f.Name));
            Assert.True(files.Sum(f => f.Size) <= 20_000 + 400, $"{files.Sum(f => f.Size)} bytes kept");

            // The newest lines are kept, newest first across both files, and the oldest are gone.
            var entries = store.Query(new AppLogQuery(Limit: AppLogStore.MaxLimit)).Entries;
            Assert.StartsWith("line 499", entries[0].Message, StringComparison.Ordinal);
            Assert.Equal(entries.OrderByDescending(e => e.Time).Select(e => e.Message), entries.Select(e => e.Message));
            Assert.DoesNotContain(entries, e => e.Message.StartsWith("line 000", StringComparison.Ordinal));
            Assert.NotNull(store.PathOf("bigarr-2026-12-01.1.log"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static AppLogEntry Entry(DateTime time, AppLogLevel level, string message, string? task = null) =>
        new(time, level, "Tests", message, null, task, task is null ? null : "run1");
}
