namespace Bigarr.Api.Infrastructure.Events;

/// <summary>Bound from <c>Bigarr:Notifications</c> (env: <c>Bigarr__Notifications__TimeoutSeconds</c>…).</summary>
public sealed class NotificationsOptions
{
    public const string Section = "Bigarr:Notifications";

    /// <summary>Radarr-like escalation between two attempts at the same delivery; the last value repeats.</summary>
    public static readonly int[] DefaultRetryDelaysMinutes = [1, 5, 15, 60, 180, 360, 720, 1440];

    public bool Enabled { get; set; } = true;

    public int TimeoutSeconds { get; set; } = 30;

    /// <summary>After this many failed attempts a delivery is given up; a manual retry starts it over.</summary>
    public int MaxAttempts { get; set; } = 10;

    public int[] RetryDelaysMinutes { get; set; } = DefaultRetryDelaysMinutes;

    /// <summary>How often the sender looks for due deliveries when nothing woke it up.</summary>
    public int SweepSeconds { get; set; } = 60;

    /// <summary>Dispatched events (and their deliveries) older than this are purged by the maintenance job.</summary>
    public int RetentionDays { get; set; } = 14;

    /// <summary>The <c>applicationUrl</c> of Radarr-format payloads (Radarr's Settings → General → Application URL); empty like Radarr's default.</summary>
    public string? ApplicationUrl { get; set; } = string.Empty;

    /// <summary>
    /// A Discord message gathering a season pack's episodes waits this long after the last one imported, in case
    /// another follows. 0 sends each import on its own.
    /// </summary>
    public int GroupQuietSeconds { get; set; } = 30;

    /// <summary>However many imports keep coming, the gathered message goes this long after the first one.</summary>
    public int GroupMaxSeconds { get; set; } = 300;

    /// <summary>
    /// A gathering delivery due sooner than this takes no more events: the sender may already hold it, and an event
    /// added then would be marked sent without having been.
    /// </summary>
    public static readonly TimeSpan GroupJoinMargin = TimeSpan.FromSeconds(5);

    public TimeSpan RetryDelay(int attempts)
    {
        var delays = RetryDelaysMinutes is { Length: > 0 } ? RetryDelaysMinutes : DefaultRetryDelaysMinutes;
        return TimeSpan.FromMinutes(Math.Max(0, delays[Math.Clamp(attempts - 1, 0, delays.Length - 1)]));
    }
}
