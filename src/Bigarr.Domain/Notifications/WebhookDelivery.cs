using Bigarr.Domain.Events;

namespace Bigarr.Domain.Notifications;

public enum WebhookDeliveryState
{
    Pending = 1,
    Delivered = 2,

    /// <summary>Every retry failed; only a manual retry sends it again.</summary>
    GivenUp = 3,
}

/// <summary>
/// One event to one endpoint. The row is the retry state: the sender picks up whatever is due, so a
/// delivery that failed just before a restart is tried again after it.
/// </summary>
public sealed class WebhookDelivery
{
    public long Id { get; set; }

    public long EventId { get; set; }

    public OutboxEvent Event { get; set; } = null!;

    public int EndpointId { get; set; }

    public NotificationEndpoint Endpoint { get; set; } = null!;

    /// <summary>Snapshot of the event type, for lists and filters without a join.</summary>
    public required string EventType { get; set; }

    /// <summary>
    /// For a Radarr-format delivery about a film: the version that is the Radarr movie of the payload. A film deleted
    /// under the <c>all</c> view makes one delivery per version. No foreign key: the version may be gone already.
    /// </summary>
    public int? VersionId { get; set; }

    /// <summary>
    /// What gathers several events into this one delivery: a Discord message about a season pack's episodes rather
    /// than one per file (<see cref="WebhookRouting.GroupKey"/>). Null for a delivery that stays about one event.
    /// </summary>
    public string? GroupKey { get; set; }

    /// <summary>
    /// The events gathered after <see cref="EventId"/>, in the order they came. Null while the delivery is about one
    /// event. No foreign key: they are purged with the first, being younger, never before it.
    /// </summary>
    public List<long>? GroupedEventIds { get; set; }

    public int Attempts { get; set; }

    /// <summary>Null once delivered or given up.</summary>
    public DateTime? NextAttemptAt { get; set; }

    public DateTime? LastAttemptAt { get; set; }

    public DateTime? DeliveredAt { get; set; }

    public int? LastStatusCode { get; set; }

    public string? LastError { get; set; }

    [SetWhenAdded]
    public DateTime CreatedAt { get; set; }

    public WebhookDeliveryState State =>
        DeliveredAt is not null ? WebhookDeliveryState.Delivered
        : NextAttemptAt is null ? WebhookDeliveryState.GivenUp
        : WebhookDeliveryState.Pending;
}
