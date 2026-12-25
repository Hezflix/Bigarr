using System.Net;
using System.Net.Http.Json;
using Bigarr.Api.Features.Import;
using Bigarr.Api.Features.Search;
using Bigarr.Api.Features.Server.Health;
using Bigarr.Api.Features.Server.Tasks;
using Bigarr.Api.Tests.Auth;
using Bigarr.Domain.Events;
using Bigarr.Domain.History;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Bigarr.Api.Tests.Import.ImportTestHelpers;

namespace Bigarr.Api.Tests.Server;

/// <summary>The scheduler is a table plus an API; the health checks say what stops the loop.</summary>
public sealed class TasksAndHealthTests(BigarrApiFactory factory) : IClassFixture<BigarrApiFactory>
{
    [Fact]
    public async Task Tasks_are_listed_and_run_on_demand()
    {
        var client = await ClientAsync(factory);

        var tasks = (await client.GetFromJsonAsync<List<ScheduledTaskResponse>>("/api/v1/system/tasks", Json))!;
        // Every job is registered. A new one does not have to be added here.
        Assert.Superset(new HashSet<string> { Bigarr.Api.Features.Server.Backup.BackupJob.JobName, CutoffUnmetSearchJob.JobName, HealthCheckJob.JobName, MediaMaintenanceJob.JobName, Bigarr.Api.Features.Movies.MetadataRefreshJob.JobName, Bigarr.Api.Features.Playback.PlexHistoryJob.JobName, Bigarr.Api.Features.Playback.ServerAccessJob.JobName, Bigarr.Api.Features.Shadow.RadarrFollowJob.JobName, Bigarr.Api.Features.Requests.RequestAvailabilityJob.JobName, RssRecheckJob.JobName, RssSyncJob.JobName, Bigarr.Api.Features.Series.SceneMappingRefreshJob.JobName, Bigarr.Api.Features.Library.Semantic.SemanticIndexJob.JobName, Bigarr.Api.Features.SeriesFilms.SeriesFilmLinkJob.JobName, Bigarr.Api.Features.Series.SeriesRefreshJob.JobName, Bigarr.Api.Features.Shadow.SonarrFollowJob.JobName }, tasks.Select(t => t.Name).ToHashSet());

        // The scheduler is off in the tests, like in shadow mode: only the read-only jobs (Plex, request availability) keep their schedule.
        var scheduled = tasks.Where(t => t.Enabled).ToList();
        Assert.Equal([Bigarr.Api.Features.Playback.PlexHistoryJob.JobName, Bigarr.Api.Features.Playback.ServerAccessJob.JobName, Bigarr.Api.Features.Requests.RequestAvailabilityJob.JobName], scheduled.Select(t => t.Name).OrderBy(n => n, StringComparer.Ordinal));
        Assert.All(scheduled, t => Assert.NotNull(t.NextRunAt));
        Assert.All(tasks.Except(scheduled), t => Assert.Null(t.NextRunAt));
        Assert.Equal(60, tasks.Single(t => t.Name == CutoffUnmetSearchJob.JobName).IntervalMinutes);

        var run = await client.PostAsync($"/api/v1/system/tasks/{RssSyncJob.JobName}/run", null);
        Assert.Equal(HttpStatusCode.OK, run.StatusCode);
        var outcome = (await run.Content.ReadFromJsonAsync<TaskRunResponse>(Json))!;
        Assert.True(outcome.Success);
        Assert.Equal("No indexer has RSS enabled", outcome.Summary);

        var maintenance = (await (await client.PostAsync($"/api/v1/system/tasks/{MediaMaintenanceJob.JobName}/run", null)).Content.ReadFromJsonAsync<TaskRunResponse>(Json))!;
        Assert.True(maintenance.Success);
        Assert.Contains("purged", maintenance.Summary, StringComparison.Ordinal);

        tasks = (await client.GetFromJsonAsync<List<ScheduledTaskResponse>>("/api/v1/system/tasks", Json))!;
        var rss = tasks.Single(t => t.Name == RssSyncJob.JobName);
        Assert.Equal(outcome.RanAt, rss.LastRunAt);
        Assert.Equal(outcome.Summary, rss.LastSummary);
        Assert.True(rss.LastSucceeded);
        Assert.NotNull(rss.LastDurationMs);

        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync("/api/v1/system/tasks/nope/run", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateAnonymousClient().GetAsync("/api/v1/system/tasks")).StatusCode);
    }

    [Fact]
    public async Task A_restart_neither_raises_standing_issues_again_nor_forgets_to_resolve_one_fixed_meanwhile()
    {
        var configDirectory = Path.Combine(Path.GetTempPath(), $"bigarr-health-restart-{Guid.NewGuid():N}");
        int raisedBefore;

        // First life: nothing is configured, the check raises its warnings once.
        using (var first = new ConfiguredBigarrApiFactory(configDirectory, null, deleteOnDispose: false))
        {
            var client = await ClientAsync(first);
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/v1/health/check", null)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/v1/health/check", null)).StatusCode);
            raisedBefore = await EventsAsync(first, "healthIssue");
            Assert.True(raisedBefore >= 2, "the indexer and download client warnings were expected");
            Assert.Equal(0, await EventsAsync(first, "healthRestored"));
        }

        // Second life on the same database: one cause is fixed before the first check of this life.
        using (var second = new ConfiguredBigarrApiFactory(configDirectory, null, deleteOnDispose: true))
        {
            var client = await ClientAsync(second);
            var indexer = await AddMockIndexerAsync(client, "Mock health restart");
            var health = (await (await client.PostAsync("/api/v1/health/check", null)).Content.ReadFromJsonAsync<HealthResponse>(Json))!;
            Assert.DoesNotContain(health.Issues, i => i.Source == "indexers");
            Assert.Contains(health.Issues, i => i.Source == "downloadClients");

            // The download client warning was already standing: not raised again. The indexer one went away: resolved.
            Assert.Equal(raisedBefore, await EventsAsync(second, "healthIssue"));
            Assert.Equal(1, await EventsAsync(second, "healthRestored"));
            await client.DeleteAsync($"/api/v1/indexers/{indexer.Id}");
        }
    }

    [Fact]
    public async Task An_issue_whose_wording_changes_between_checks_is_raised_once()
    {
        var clock = new Indexers.MutableTimeProvider(DateTimeOffset.UtcNow);
        await using var app = new ConfiguredBigarrApiFactory(null, new Dictionary<string, string>
        {
            // The RSS check only speaks when the scheduler is on; no pass runs in the test, so the sync is overdue.
            ["Bigarr:Scheduler:Enabled"] = "true",
            ["Bigarr:Rss:InitialDelaySeconds"] = "3600",
        }, time: clock);
        var client = await ClientAsync(app);
        await AddMockIndexerAsync(client, "Mock health rss");

        clock.Advance(TimeSpan.FromMinutes(40));
        var first = (await (await client.PostAsync("/api/v1/health/check", null)).Content.ReadFromJsonAsync<HealthResponse>(Json))!;
        clock.Advance(TimeSpan.FromMinutes(10));
        var second = (await (await client.PostAsync("/api/v1/health/check", null)).Content.ReadFromJsonAsync<HealthResponse>(Json))!;

        // The count of minutes in the text moved on, the issue did not.
        var before = Assert.Single(first.Issues, i => i.Source == "rss");
        var after = Assert.Single(second.Issues, i => i.Source == "rss");
        Assert.NotEqual(before.Message, after.Message);

        Assert.Equal(1, await EventsAsync(app, "healthIssue", "rss"));
        Assert.Equal(0, await EventsAsync(app, "healthRestored", "rss"));
    }

    [Fact]
    public async Task Health_counts_the_imports_of_the_last_day_that_had_to_copy()
    {
        await using var app = new ConfiguredBigarrApiFactory(null, null);
        var client = await ClientAsync(app);
        var now = DateTime.UtcNow;
        await AddAsync(
            Line(HistoryEventType.Imported, now.AddHours(-1), ("transfer", "Hardlinked")),
            Line(HistoryEventType.Imported, now.AddHours(-1), ("transfer", "Copied"), ("manual", "true")),
            Line(HistoryEventType.Grabbed, now.AddHours(-1), ("transfer", "Copied")),
            Line(HistoryEventType.Imported, now.AddHours(-25), ("transfer", "Copied")));
        Assert.DoesNotContain((await CheckAsync()).Issues, i => i.Source == "imports");

        await AddAsync(
            Line(HistoryEventType.Imported, now.AddHours(-1), ("transfer", "Copied")),
            Line(HistoryEventType.Upgraded, now.AddHours(-23), ("transfer", "Copied")));
        var issue = Assert.Single((await CheckAsync()).Issues, i => i.Source == "imports");
        Assert.Equal(HealthIssueType.Warning, issue.Type);
        Assert.StartsWith("2 import(s) in the last 24 hours had to copy", issue.Message, StringComparison.Ordinal);

        static HistoryEvent Line(HistoryEventType type, DateTime at, params (string Key, string Value)[] data) =>
            new() { EventType = type, CreatedAt = at, Data = data.ToDictionary(d => d.Key, d => d.Value) };

        async Task AddAsync(params HistoryEvent[] lines)
        {
            using var scope = app.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Bigarr.Api.Infrastructure.Persistence.BigarrDbContext>();
            db.History.AddRange(lines);
            await db.SaveChangesAsync();
        }

        async Task<HealthResponse> CheckAsync() =>
            (await (await client.PostAsync("/api/v1/health/check", null)).Content.ReadFromJsonAsync<HealthResponse>(Json))!;
    }

    private static async Task<int> EventsAsync(BigarrApiFactory app, string type, string source)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Bigarr.Api.Infrastructure.Persistence.BigarrDbContext>();
        var marker = $"\"source\":\"{source}\"";
        return await db.Outbox.AsNoTracking().Where(e => e.Type == type).CountAsync(e => e.Payload.Contains(marker));
    }

    private static async Task<int> EventsAsync(BigarrApiFactory app, string type)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Bigarr.Api.Infrastructure.Persistence.BigarrDbContext>();
        return await db.Outbox.AsNoTracking().CountAsync(e => e.Type == type);
    }

    [Fact]
    public async Task Health_reports_what_is_missing_and_settles_once_configured()
    {
        var client = await ClientAsync(factory);

        var health = (await client.GetFromJsonAsync<HealthResponse>("/api/v1/health", Json))!;
        Assert.NotNull(health.CheckedAt);
        Assert.Contains(health.Issues, i => i.Source == "indexers" && i.Type == HealthIssueType.Warning && i.Message.StartsWith("No indexer is configured", StringComparison.Ordinal));
        Assert.Contains(health.Issues, i => i.Source == "downloadClients" && i.Type == HealthIssueType.Warning);
        Assert.Contains(health.Issues, i => i.Source == "metadata" && i.Type == HealthIssueType.Notice);

        var indexer = await AddMockIndexerAsync(client, "Mock health");
        var downloadClient = await AddMockClientAsync(client, "Mock health qbt");
        var missingRoot = await client.PostAsJsonAsync("/api/v1/rootfolders", new Bigarr.Api.Features.Library.AddRootFolderRequest(Path.Combine(Path.GetTempPath(), $"bigarr-gone-{Guid.NewGuid():N}")));
        try
        {
            var recheck = await client.PostAsync("/api/v1/health/check", null);
            Assert.Equal(HttpStatusCode.OK, recheck.StatusCode);
            health = (await recheck.Content.ReadFromJsonAsync<HealthResponse>(Json))!;
            Assert.DoesNotContain(health.Issues, i => i.Source == "indexers");
            Assert.DoesNotContain(health.Issues, i => i.Source == "downloadClients");
            Assert.Equal(2, health.Issues.Count(i => i.Source == "mock" && i.Type == HealthIssueType.Notice));
            if (missingRoot.StatusCode == HttpStatusCode.Created)
            {
                // The root folder was created on disk by the API; delete it to simulate an unmounted drive.
                var root = (await missingRoot.Content.ReadFromJsonAsync<Bigarr.Api.Features.Library.RootFolderResponse>(Json))!;
                TryDelete(root.Path);
                health = (await (await client.PostAsync("/api/v1/health/check", null)).Content.ReadFromJsonAsync<HealthResponse>(Json))!;
                Assert.Contains(health.Issues, i => i.Source == "rootFolders" && i.Type == HealthIssueType.Error && i.Message.Contains(root.Path, StringComparison.Ordinal));
                await client.DeleteAsync($"/api/v1/rootfolders/{root.Id}");
            }

            // Errors first, then warnings, then notices.
            var order = health.Issues.Select(i => i.Type).ToList();
            Assert.Equal(order.OrderByDescending(t => t).ToList(), order);
        }
        finally
        {
            await client.DeleteAsync($"/api/v1/downloadclients/{downloadClient.Id}");
            await client.DeleteAsync($"/api/v1/indexers/{indexer.Id}");
        }
    }
}
