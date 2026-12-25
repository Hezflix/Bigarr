using System.Text;
using Bigarr.Api.Features.Server.Tasks;
using Bigarr.Api.Infrastructure;
using Bigarr.Api.Infrastructure.Auth;
using Bigarr.Api.Infrastructure.Logging;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Bigarr.Api.Features.Server.Logs;

/// <summary>A page of the app log, newest first; <see cref="More"/> when older entries match (ask again with <c>before</c>).</summary>
public sealed record LogPageResponse(List<AppLogEntry> Entries, bool More);

/// <summary>One run of a scheduled task and what it logged, oldest first.</summary>
public sealed record TaskRunLogResponse(string RunId, DateTime StartedAt, DateTime EndedAt, AppLogLevel HighestLevel, List<AppLogEntry> Entries);

public static class LogsEndpoints
{
    /// <summary>The runs a task's log view goes back over.</summary>
    public const int TaskRuns = 10;

    public static IEndpointRouteBuilder MapLogs(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/system/logs").WithTags("System").RequireAuthorization(AuthPolicies.Api);

        // level: trace, debug, information (the default), warning, error or critical; the minimum shown.
        group.MapGet("/", Results<Ok<LogPageResponse>, ProblemHttpResult> (AppLogStore store, string? level, string? search, string? task, DateTime? before, int? limit, CancellationToken cancellationToken) =>
        {
            var minLevel = AppLogLevel.Information;
            if (level is not null && (!Enum.TryParse(level, ignoreCase: true, out minLevel) || !Enum.IsDefined(minLevel)))
            {
                return Failure.Invalid("Unknown log level", $"'{level}' is not one of trace, debug, information, warning, error, critical.").ToProblem();
            }

            var (entries, more) = store.Query(new AppLogQuery(minLevel, search, task, null, before?.ToUniversalTime(), limit ?? 200), cancellationToken);
            return TypedResults.Ok(new LogPageResponse(entries, more));
        });

        group.MapGet("/files", (AppLogStore store) => TypedResults.Ok(store.Files()));

        // The day's file as plain text, one line an entry: what to attach to a bug report.
        group.MapGet("/files/{name}", Results<FileContentHttpResult, NotFound> (string name, AppLogStore store) =>
            store.PathOf(name) is { } path
                ? TypedResults.File(Encoding.UTF8.GetBytes(AppLogStore.AsText(path)), "text/plain; charset=utf-8", Path.ChangeExtension(name, ".txt"))
                : TypedResults.NotFound());

        // A task's last runs, each with everything logged while it ran (Debug included: a run is short and asked for).
        app.MapGet("/api/v1/system/tasks/{name}/logs", Results<Ok<List<TaskRunLogResponse>>, ProblemHttpResult> (string name, AppLogStore store, TaskRunner runner, CancellationToken cancellationToken) =>
            {
                if (!runner.Exists(name))
                {
                    return Failure.NotFound($"Task '{name}'").ToProblem();
                }

                var (entries, _) = store.Query(new AppLogQuery(AppLogLevel.Trace, Task: name, Limit: AppLogStore.MaxLimit), cancellationToken);
                var runs = entries
                    .Where(e => e.RunId is not null)
                    .GroupBy(e => e.RunId!, StringComparer.Ordinal)
                    .Take(TaskRuns)
                    .Select(run =>
                    {
                        var ordered = run.OrderBy(e => e.Time).ToList();
                        return new TaskRunLogResponse(run.Key, ordered[0].Time, ordered[^1].Time, ordered.Max(e => e.Level), ordered);
                    })
                    .ToList();
                return TypedResults.Ok(runs);
            })
            .WithTags("System")
            .RequireAuthorization(AuthPolicies.Api);

        return app;
    }
}
