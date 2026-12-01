using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Domain.Events;
using Bigarr.Domain.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Bigarr.Api.Infrastructure.Events;

/// <summary>
/// Drains the outbox after commit: every undispatched row goes to the SSE stream and becomes one
/// <see cref="WebhookDelivery"/> per subscribed endpoint, then is stamped dispatched. A Discord episode import joins the
/// delivery still gathering its season pack instead (<see cref="WebhookRouting.GroupKey"/>), which then waits for the
/// next file, up to a deadline. Woken by the save interceptor,
/// with a slow sweep as a safety net.
/// </summary>
public sealed class OutboxDispatcher(IServiceScopeFactory scopeFactory, OutboxSignal signal, WebhookSignal webhooks, EventStream stream, IOptions<NotificationsOptions> options, TimeProvider time, ILogger<OutboxDispatcher> logger) : BackgroundService
{
    public static readonly TimeSpan Sweep = TimeSpan.FromSeconds(30);

    public const int BatchSize = 200;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    while (await DispatchBatchAsync(stoppingToken) == BatchSize)
                    {
                        // keep going while the table still has undispatched rows
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Outbox dispatch crashed");
                }

                await signal.WaitAsync(Sweep, time, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // shutting down
        }
    }

    /// <summary>Also called by the tests through the scoped <see cref="Dispatch"/> helper.</summary>
    private async Task<int> DispatchBatchAsync(CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BigarrDbContext>();
        var now = time.GetUtcNow().UtcDateTime;

        var events = await db.Outbox.Where(e => e.DispatchedAt == null).OrderBy(e => e.Id).Take(BatchSize).ToListAsync(ct);
        if (events.Count == 0)
        {
            return 0;
        }

        var endpoints = await db.NotificationEndpoints.AsNoTracking().Include(e => e.Tags).Where(e => e.Enabled).ToListAsync(ct);
        var parsed = endpoints.Count == 0 ? [] : events.ToDictionary(e => e.Id, e => EventJson.Deserialize(e.Type, e.Payload));
        var (tags, seriesTags) = await LiveTagsAsync(db, endpoints, parsed.Values, ct);
        IEnumerable<int> TagsOf(VersionRef version) => version.Tags is { Count: > 0 } snapshot ? snapshot.Select(t => t.Id) : tags.GetValueOrDefault(version.Id) ?? [];
        // A series version's tags add to its show's; the snapshot only has the version's, so the live ones win while the version exists.
        IEnumerable<int> SeriesTagsOf(SeriesVersionRef version) => seriesTags.GetValueOrDefault(version.Id) ?? (version.Tags ?? []).Select(t => t.Id);

        var settings = options.Value;
        var quiet = TimeSpan.FromSeconds(Math.Max(0, settings.GroupQuietSeconds));
        var longest = TimeSpan.FromSeconds(Math.Max(settings.GroupQuietSeconds, settings.GroupMaxSeconds));
        var gathering = new Dictionary<(int EndpointId, string Key), WebhookDelivery?>();

        var deliveries = 0;
        foreach (var outboxEvent in events)
        {
            var domainEvent = parsed.GetValueOrDefault(outboxEvent.Id);
            foreach (var endpoint in endpoints)
            {
                foreach (var versionId in WebhookRouting.Deliveries(endpoint, outboxEvent.Type, domainEvent, TagsOf, SeriesTagsOf))
                {
                    var key = quiet > TimeSpan.Zero ? WebhookRouting.GroupKey(endpoint, domainEvent) : null;
                    if (key is not null && await GatheringAsync(endpoint.Id, key) is { } open)
                    {
                        // Another file of the same pack: it joins the message, which waits for the next one or its deadline.
                        open.GroupedEventIds = [.. open.GroupedEventIds ?? [], outboxEvent.Id];
                        open.NextAttemptAt = Min(now + quiet, open.CreatedAt + longest);
                        continue;
                    }

                    var delivery = new WebhookDelivery
                    {
                        EventId = outboxEvent.Id,
                        EndpointId = endpoint.Id,
                        EventType = outboxEvent.Type,
                        VersionId = versionId,
                        GroupKey = key,
                        NextAttemptAt = key is null ? now : now + quiet,
                        CreatedAt = now,
                    };
                    db.WebhookDeliveries.Add(delivery);
                    if (key is not null)
                    {
                        gathering[(endpoint.Id, key)] = delivery;
                    }

                    deliveries++;
                }
            }

            outboxEvent.DispatchedAt = now;
        }

        await db.SaveChangesAsync(ct);

        // Published after the commit: a listener never learns about an event that could still roll back.
        foreach (var outboxEvent in events)
        {
            stream.Publish(new ServerEvent(outboxEvent.Id, outboxEvent.Type, outboxEvent.Payload, outboxEvent.CreatedAt));
        }

        if (deliveries > 0)
        {
            webhooks.Notify();
        }

        logger.LogDebug("Dispatched {Events} event(s) into {Deliveries} webhook deliver(ies)", events.Count, deliveries);
        return events.Count;

        // A delivery of the group not tried yet, not about to be, and not past its deadline: one created in this batch, else in the table.
        async Task<WebhookDelivery?> GatheringAsync(int endpointId, string key)
        {
            // Within the batch, unsaved or just checked: the sender cannot be holding it yet.
            if (gathering.TryGetValue((endpointId, key), out var known))
            {
                return known;
            }

            var joinable = now + NotificationsOptions.GroupJoinMargin;
            var since = now - longest;
            var found = await db.WebhookDeliveries
                .Where(d => d.EndpointId == endpointId && d.GroupKey == key && d.DeliveredAt == null && d.LastAttemptAt == null
                    && d.NextAttemptAt > joinable && d.CreatedAt > since)
                .OrderByDescending(d => d.Id)
                .FirstOrDefaultAsync(ct);
            gathering[(endpointId, key)] = found;
            return found;
        }
    }

    private static DateTime Min(DateTime a, DateTime b) => a < b ? a : b;

    /// <summary>
    /// The snapshot's tags decide; a version whose snapshot has none may just not have had them loaded by the slice
    /// that published, so its current tags are read, once per batch and only when an endpoint filters on tags.
    /// </summary>
    private static async Task<(Dictionary<int, List<int>> Films, Dictionary<int, List<int>> Series)> LiveTagsAsync(BigarrDbContext db, List<NotificationEndpoint> endpoints, IEnumerable<DomainEvent?> events, CancellationToken ct)
    {
        if (!endpoints.Any(e => e.Tags.Count > 0))
        {
            return ([], []);
        }

        var known = events.OfType<DomainEvent>().ToList();
        var ids = known.SelectMany(WebhookRouting.Subjects).Where(v => v.Tags is not { Count: > 0 }).Select(v => v.Id).Distinct().ToList();
        var seriesIds = known.SelectMany(WebhookRouting.SeriesSubjects).Select(v => v.Id).Distinct().ToList();
        var films = ids.Count == 0
            ? []
            : (await db.MovieVersions.AsNoTracking().Where(v => ids.Contains(v.Id)).Select(v => new { v.Id, Tags = v.Tags.Select(t => t.Id).ToList() }).ToListAsync(ct))
                .ToDictionary(r => r.Id, r => r.Tags);

        // A series version's tags add to its series' (Sonarr has them on the series): both count.
        var series = seriesIds.Count == 0
            ? []
            : (await db.SeriesVersions.AsNoTracking().Where(v => seriesIds.Contains(v.Id))
                    .Select(v => new { v.Id, Tags = v.Tags.Select(t => t.Id).Concat(v.Series.Tags.Select(t => t.Id)).ToList() }).ToListAsync(ct))
                .ToDictionary(r => r.Id, r => r.Tags.Distinct().ToList());
        return (films, series);
    }
}
