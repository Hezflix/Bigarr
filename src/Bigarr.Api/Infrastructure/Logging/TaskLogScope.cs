namespace Bigarr.Api.Infrastructure.Logging;

/// <summary>A run of a scheduled task: what every entry logged while it runs is tagged with.</summary>
public sealed record TaskRunTag(string Task, string RunId);

/// <summary>
/// The task run in progress on this flow of execution. Ambient (an <see cref="AsyncLocal{T}"/>) so that whatever the job
/// calls, and the work it starts, is filed under the run without passing anything down.
/// </summary>
public static class TaskLogScope
{
    private static readonly AsyncLocal<TaskRunTag?> CurrentRun = new();

    public static TaskRunTag? Current => CurrentRun.Value;

    /// <summary>Tags what is logged from here with the run, until the returned scope is disposed.</summary>
    public static IDisposable Begin(string task, string runId)
    {
        var previous = CurrentRun.Value;
        CurrentRun.Value = new TaskRunTag(task, runId);
        return new Restore(previous);
    }

    private sealed class Restore(TaskRunTag? previous) : IDisposable
    {
        public void Dispose() => CurrentRun.Value = previous;
    }
}
