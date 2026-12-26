using System.Collections.Concurrent;
using Bigarr.Api.Features.Notifications.Discord;
using Bigarr.Api.Features.Notifications.Radarr;
using Bigarr.Api.Infrastructure.Persistence;
using Bigarr.Domain.Auth;
using Bigarr.Domain.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Bigarr.Api.Infrastructure.Events;

/// <summary>
/// Sends due <see cref="WebhookDelivery"/> rows and writes the outcome back on the row. A failure
/// schedules the next attempt with an escalating delay; after <see cref="NotificationsOptions.MaxAttempts"/> the
/// delivery is given up until a manual retry. A 429 is no failure: the delivery, and every other one due for the same
/// endpoint, waits what the receiver asked (Discord's <c>Retry-After</c>), without spending an attempt. A Discord
/// delivery that gathered several events (a season pack's episodes) posts them as one message. On startup
/// every pending delivery is due at once: whatever was waiting when the process stopped is replayed.
/// Each endpoint with something due has its own lane, so one that hangs holds back its own deliveries only. A lane
/// sends one delivery at a time, in order, and an endpoint never has two: only <see cref="ExecuteAsync"/> starts them.
/// </summary>
public sealed class WebhookSender(IServiceScopeFactory scopeFactory, WebhookSignal signal, IOptions<NotificationsOptions> options, TimeProvider time, ILogger<WebhookSender> logger) : BackgroundService
{
    public const int BatchSize = 50;

    /// <summary>How many lanes send at the same time; the others wait for a slot.</summary>
    public const int MaxLanes = 8;

    /// <summary>A lane gives its slot back after this long, so that hanging endpoints cannot keep them all.</summary>
    private static readonly TimeSpan Turn = TimeSpan.FromSeconds(1);

    /// <summary>The running lanes by endpoint id. A lane removes itself, then has the sender look again.</summary>
    private readonly ConcurrentDictionary<int, Task> _lanes = new();

    private readonly SemaphoreSlim _slots = new(MaxLanes, MaxLanes);

    /// <summary>SQLite has one writer: lanes take turns to save instead of running into its busy wait.</summary>
    private readonly SemaphoreSlim _saving = new(1, 1);

    /// <summary>Left free between the saves of two lanes: back to back, they would keep the rest of the app from writing.</summary>
    private static readonly TimeSpan SaveGap = TimeSpan.FromMilliseconds(2);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        if (!settings.Enabled)
        {
            logger.LogInformation("Webhook sending disabled (Bigarr:Notifications:Enabled = false)");
            return;
        }

        try
        {
            await ReplayPendingAsync(stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                DateTime? nextDue = null;
                try
                {
                    nextDue = await StartLanesAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Webhook sending crashed");
                }

                await signal.WaitAsync(NextLook(settings, nextDue), time, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // shutting down
        }
        finally
        {
            // The requests on the wire are cancelled; an outcome already known is still written.
            await Task.WhenAll(_lanes.Values);
        }
    }

    private TimeSpan NextLook(NotificationsOptions settings, DateTime? nextDue)
    {
        var sweep = TimeSpan.FromSeconds(Math.Max(1, settings.SweepSeconds));
        if (nextDue is null)
        {
            return sweep;
        }

        var left = nextDue.Value - time.GetUtcNow().UtcDateTime;
        return left < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : left < sweep ? left : sweep;
    }

    /// <summary>A restart makes every pending delivery due now: the wait was a wall-clock delay, and the process was down anyway.</summary>
    private async Task ReplayPendingAsync(CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BigarrDbContext>();
        var now = time.GetUtcNow().UtcDateTime;
        var replayed = await db.WebhookDeliveries
            .Where(d => d.DeliveredAt == null && d.NextAttemptAt != null && d.NextAttemptAt > now)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.NextAttemptAt, now), ct);
        if (replayed > 0)
        {
            logger.LogInformation("{Count} webhook deliver(ies) left pending by the previous run are replayed now", replayed);
        }
    }

    /// <summary>
    /// Starts a lane for each endpoint that has something due and none running. Returns when the earliest delivery left
    /// waiting is due: a rate limit or a gathered Discord message waits seconds, not a sweep.
    /// </summary>
    private async Task<DateTime?> StartLanesAsync(CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BigarrDbContext>();
        var now = time.GetUtcNow().UtcDateTime;
        var pending = db.WebhookDeliveries.AsNoTracking().Where(d => d.DeliveredAt == null && d.NextAttemptAt != null);

        foreach (var endpointId in await pending.Where(d => d.NextAttemptAt <= now).Select(d => d.EndpointId).Distinct().ToListAsync(ct))
        {
            if (!_lanes.ContainsKey(endpointId))
            {
                // Listed before it runs, so that it cannot remove itself first.
                var lane = new Task<Task>(() => LaneAsync(endpointId, ct));
                _lanes[endpointId] = lane.Unwrap();
                lane.Start(TaskScheduler.Default);
            }
        }

        return await pending.Where(d => d.NextAttemptAt > now).MinAsync(d => d.NextAttemptAt, ct);
    }

    /// <summary>Sends what is due for one endpoint, a turn at a time, until nothing is. Never throws.</summary>
    private async Task LaneAsync(int endpointId, CancellationToken ct)
    {
        var crashed = false;
        try
        {
            bool more;
            do
            {
                await _slots.WaitAsync(ct);
                try
                {
                    more = await SendDueAsync(endpointId, ct);
                }
                finally
                {
                    _slots.Release();
                }
            }
            while (more);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // shutting down
        }
        catch (Exception ex)
        {
            crashed = true;
            logger.LogError(ex, "Webhook sending crashed");
        }

        _lanes.TryRemove(endpointId, out _);
        if (!crashed)
        {
            // Something may have become due since the lane last looked, or wait for less than a sweep. After a crash the
            // next look is soon enough: looking at once could crash again without end.
            signal.Notify();
        }
    }

    /// <summary>One turn of a lane: a batch, or what a second allows. True when more may be due.</summary>
    private async Task<bool> SendDueAsync(int endpointId, CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BigarrDbContext>();
        var client = scope.ServiceProvider.GetRequiredService<WebhookClient>();
        var settings = options.Value;
        var now = time.GetUtcNow().UtcDateTime;

        var due = await db.WebhookDeliveries
            .Include(d => d.Event)
            .Where(d => d.EndpointId == endpointId && d.DeliveredAt == null && d.NextAttemptAt != null && d.NextAttemptAt <= now)
            .OrderBy(d => d.Id)
            .Take(BatchSize)
            .ToListAsync(ct);

        var started = time.GetTimestamp();
        DateTime? rateLimitedUntil = null;
        List<User>? users = null;
        foreach (var delivery in due)
        {
            ct.ThrowIfCancellationRequested();
            if (rateLimitedUntil is not null)
            {
                // The endpoint asked to wait: sending the rest now would only be refused again.
                delivery.NextAttemptAt = rateLimitedUntil;
            }
            else if (time.GetElapsedTime(started) >= Turn)
            {
                return true;
            }
            else if (await db.NotificationEndpoints.AsNoTracking().FirstOrDefaultAsync(e => e.Id == endpointId, ct) is { } endpoint)
            {
                // Read for each delivery: one edited or switched off meanwhile counts from the next delivery on.
                await AttemptAsync(delivery, endpoint);
            }
            else
            {
                // Deleted, and its deliveries with it.
                return false;
            }

            // Each outcome is written as soon as it is known, and whatever the shutdown says: a delivery the receiver
            // accepted must never be sent again because a later one in the batch was interrupted or lost its endpoint.
            await _saving.WaitAsync(CancellationToken.None);
            try
            {
                await db.SaveChangesAsync(CancellationToken.None);
            }
            catch (DbUpdateConcurrencyException)
            {
                // The endpoint was deleted while its delivery was on the wire; the row went with it.
                db.Entry(delivery).State = EntityState.Detached;
            }
            finally
            {
                if (_lanes.Count > 1)
                {
                    await Task.Delay(SaveGap, CancellationToken.None);
                }

                _saving.Release();
            }
        }

        return due.Count == BatchSize;

        // The events a gathered delivery carries, its first one included, in order; those purged meanwhile are left out.
        async Task<List<(string Type, string Payload)>> GatheredAsync(WebhookDelivery delivery)
        {
            var ids = delivery.GroupedEventIds ?? [];
            var rest = ids.Count == 0 ? [] : await db.Outbox.AsNoTracking().Where(e => ids.Contains(e.Id)).ToDictionaryAsync(e => e.Id, ct);
            return [(delivery.EventType, delivery.Event.Payload), .. ids.Where(rest.ContainsKey).Select(id => (rest[id].Type, rest[id].Payload))];
        }

        // Read when sent, not when the event happened: a user who sets their Discord id or changes their opt-ins counts
        // from the next message on, and a disabled one is never mentioned. Loaded once per turn, only for messages that mention.
        async Task<DiscordContext> DiscordContextAsync(WebhookDelivery delivery)
        {
            var parsed = EventJson.Deserialize(delivery.EventType, delivery.Event.Payload);
            if (parsed is null || Mentions.Target(parsed) is null)
            {
                return new DiscordContext(settings.ApplicationUrl);
            }

            users ??= await db.Users.AsNoTracking().Where(u => u.DiscordUserId != null && u.DisabledAt == null).ToListAsync(ct);
            return new DiscordContext(settings.ApplicationUrl, Mentions.For(parsed, users));
        }

        async Task AttemptAsync(WebhookDelivery delivery, NotificationEndpoint endpoint)
        {
            var attemptAt = time.GetUtcNow().UtcDateTime;
            if (signal.TakeRetry(delivery.Id))
            {
                // Retried by hand since the batch was loaded: the counter this copy holds is the one before the retry.
                delivery.Attempts = 0;
            }

            delivery.Attempts++;
            delivery.LastAttemptAt = attemptAt;

            if (!endpoint.Enabled)
            {
                delivery.NextAttemptAt = null;
                delivery.LastError = "Endpoint is disabled.";
                return;
            }

            var body = endpoint.Format switch
            {
                WebhookFormat.Radarr => RadarrWebhook.Body(delivery.EventType, delivery.Event.Payload, delivery.VersionId, settings.ApplicationUrl),
                WebhookFormat.Discord when delivery.GroupedEventIds is { Count: > 0 } => DiscordWebhook.Body(await GatheredAsync(delivery), endpoint.Discord, await DiscordContextAsync(delivery)),
                WebhookFormat.Discord => DiscordWebhook.Body(delivery.EventType, delivery.Event.Payload, endpoint.Discord, await DiscordContextAsync(delivery)),
                WebhookFormat.Sonarr => Features.Notifications.Sonarr.SonarrWebhook.Body(delivery.EventType, delivery.Event.Payload, delivery.VersionId, settings.ApplicationUrl),
                _ => WebhookClient.Body(delivery.EventType, delivery.EventId, delivery.Event.Payload, delivery.Event.CreatedAt, settings.ApplicationUrl),
            };
            if (body is null)
            {
                // The endpoint switched format after the delivery was created, to one that has nothing for this event.
                delivery.NextAttemptAt = null;
                delivery.LastError = endpoint.Format switch
                {
                    WebhookFormat.Discord => "The Discord format posts nothing for this event.",
                    WebhookFormat.Sonarr => "Sonarr's webhook format has nothing for this event.",
                    _ => "Radarr's webhook format has nothing for this event.",
                };
                return;
            }

            var result = await client.SendAsync(endpoint, delivery.EventType, body, delivery.Id.ToString(), ct);
            delivery.LastStatusCode = result.StatusCode;
            if (result.Success)
            {
                delivery.DeliveredAt = attemptAt;
                delivery.NextAttemptAt = null;
                delivery.LastError = null;
                logger.LogDebug("Webhook {Endpoint} accepted {EventType} #{EventId} in {Elapsed} ms", endpoint.Name, delivery.EventType, delivery.EventId, (int)result.Elapsed.TotalMilliseconds);
                return;
            }

            delivery.LastError = result.Error;
            if (signal.TakeRetry(delivery.Id))
            {
                // Retried by hand while this attempt was on the wire: the failure just seen is the one the user is
                // retrying past, so the delivery is due again now, counter at zero, instead of waiting or giving up.
                delivery.Attempts = 0;
                delivery.NextAttemptAt = attemptAt;
                logger.LogInformation("Webhook {Endpoint} failed on {EventType} #{EventId} while a retry was asked: sending again", endpoint.Name, delivery.EventType, delivery.EventId);
                return;
            }

            if (result.RetryAfter is { } wait)
            {
                // Rate limited: the attempt is given back, the delay is the receiver's, never longer than the escalation's longest.
                var longest = settings.RetryDelay(int.MaxValue);
                delivery.Attempts--;
                delivery.NextAttemptAt = attemptAt + (wait < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : wait > longest ? longest : wait);
                rateLimitedUntil = delivery.NextAttemptAt;
                logger.LogInformation("Webhook {Endpoint} is rate limited on {EventType} #{EventId}: {Error}. Next try at {Next:u}", endpoint.Name, delivery.EventType, delivery.EventId, result.Error, delivery.NextAttemptAt);
                return;
            }

            if (delivery.Attempts >= Math.Max(1, settings.MaxAttempts))
            {
                delivery.NextAttemptAt = null;
                logger.LogWarning("Webhook {Endpoint} gave up on {EventType} #{EventId} after {Attempts} attempt(s): {Error}", endpoint.Name, delivery.EventType, delivery.EventId, delivery.Attempts, result.Error);
            }
            else
            {
                var delay = settings.RetryDelay(delivery.Attempts);
                delivery.NextAttemptAt = attemptAt + (delay < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : delay);
                logger.LogWarning("Webhook {Endpoint} failed on {EventType} #{EventId} (attempt {Attempts}): {Error}. Next try at {Next:u}", endpoint.Name, delivery.EventType, delivery.EventId, delivery.Attempts, result.Error, delivery.NextAttemptAt);
            }
        }
    }
}
