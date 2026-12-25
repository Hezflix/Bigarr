using System.Net.ServerSentEvents;
using Bigarr.Api.Features.Notifications.Discord;
using Bigarr.Api.Infrastructure.Auth;
using Bigarr.Api.Infrastructure.Events;
using Bigarr.Domain.Events;
using Bigarr.Domain.Notifications;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Bigarr.Api.Features.Notifications;

public static class NotificationsEndpoints
{
    /// <summary>Well under the 60 s after which nginx, by default, cuts an answer that sends nothing.</summary>
    private static readonly TimeSpan PingInterval = TimeSpan.FromSeconds(25);

    public static IEndpointRouteBuilder MapNotifications(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/notifications").WithTags("Notifications").RequireAuthorization(AuthPolicies.Api);

        group.MapGet("/", async Task<Ok<List<NotificationEndpointResponse>>> (NotificationService notifications, CancellationToken ct) =>
            TypedResults.Ok(await notifications.ListAsync(ct)));

        group.MapGet("/events", Ok<List<NotificationEventTypeResponse>> () =>
            TypedResults.Ok(DomainEventCatalog.All
                .Select(e => new NotificationEventTypeResponse(e.Type, e.Description, WebhookRouting.RadarrEventType(e.Type), WebhookRouting.IgnoresTags(e.Type), WebhookRouting.SentToDiscord(e.Type), WebhookRouting.SonarrEventType(e.Type), WebhookRouting.MediaOf(e.Type)))
                .ToList()));

        group.MapGet("/{id:int}", async Task<Results<Ok<NotificationEndpointResponse>, NotFound>> (int id, NotificationService notifications, CancellationToken ct) =>
        {
            var endpoint = await notifications.GetAsync(id, ct);
            return endpoint is null ? TypedResults.NotFound() : TypedResults.Ok(endpoint);
        });

        group.MapPost("/", async Task<Results<Created<NotificationEndpointResponse>, ProblemHttpResult>> (NotificationEndpointRequest request, NotificationService notifications, CancellationToken ct) =>
        {
            var result = await notifications.AddAsync(request, ct);
            return result.IsSuccess ? TypedResults.Created($"/api/v1/notifications/{result.Value!.Id}", result.Value) : result.Failure!.ToProblem();
        });

        group.MapPut("/{id:int}", async Task<Results<Ok<NotificationEndpointResponse>, ProblemHttpResult>> (int id, NotificationEndpointRequest request, NotificationService notifications, CancellationToken ct) =>
        {
            var result = await notifications.UpdateAsync(id, request, ct);
            return result.IsSuccess ? TypedResults.Ok(result.Value!) : result.Failure!.ToProblem();
        });

        group.MapDelete("/{id:int}", async Task<Results<NoContent, ProblemHttpResult>> (int id, NotificationService notifications, CancellationToken ct) =>
        {
            var result = await notifications.DeleteAsync(id, ct);
            return result.IsSuccess ? TypedResults.NoContent() : result.Failure!.ToProblem();
        });

        // Test an unsaved configuration (the form) or a saved endpoint (the row).
        group.MapPost("/test", async Task<Results<Ok<WebhookTestResponse>, ProblemHttpResult>> (NotificationEndpointRequest request, NotificationService notifications, CancellationToken ct) =>
        {
            var result = await notifications.TestAsync(request, null, ct);
            return result.IsSuccess ? TypedResults.Ok(result.Value!) : result.Failure!.ToProblem();
        });

        // The Discord messages the form's settings would post, around a film and a show of the library. Nothing is posted.
        group.MapPost("/discord/preview", async Task<Ok<List<DiscordPreviewResponse>>> (DiscordPreviewRequest request, DiscordPreviewService preview, CancellationToken ct) =>
            TypedResults.Ok(await preview.PreviewAsync(request, ct)));

        // What the template editor offers for each kind of Discord message: the default with the form's field choices, the placeholders, the presets.
        group.MapPost("/discord/templates", Ok<List<DiscordTemplateKindResponse>> (DiscordPreviewRequest request) => TypedResults.Ok(DiscordPreviewService.Templates(request.Discord)));

        group.MapPost("/{id:int}/test", async Task<Results<Ok<WebhookTestResponse>, ProblemHttpResult>> (int id, NotificationService notifications, CancellationToken ct) =>
        {
            var result = await notifications.TestAsync(null, id, ct);
            return result.IsSuccess ? TypedResults.Ok(result.Value!) : result.Failure!.ToProblem();
        });

        group.MapGet("/{id:int}/deliveries", async Task<Results<Ok<List<WebhookDeliveryResponse>>, ProblemHttpResult>> (int id, int? limit, NotificationService notifications, CancellationToken ct) =>
        {
            var result = await notifications.DeliveriesAsync(id, limit, ct);
            return result.IsSuccess ? TypedResults.Ok(result.Value!) : result.Failure!.ToProblem();
        });

        group.MapPost("/deliveries/{deliveryId:long}/retry", async Task<Results<Ok<WebhookDeliveryResponse>, ProblemHttpResult>> (long deliveryId, NotificationService notifications, CancellationToken ct) =>
        {
            var result = await notifications.RetryAsync(deliveryId, ct);
            return result.IsSuccess ? TypedResults.Ok(result.Value!) : result.Failure!.ToProblem();
        });

        // text/event-stream of every dispatched event: the event name is the type, the data the payload.
        app.MapGet("/api/v1/events", (EventStream stream, TimeProvider time, IHostApplicationLifetime lifetime, CancellationToken ct) =>
                TypedResults.ServerSentEvents(ServerSentEventStreams.UntilAppStops(token => Items(stream, time, token), lifetime, ct)))
            .WithTags("Notifications")
            .RequireAuthorization(AuthPolicies.Api);

        return app;
    }

    /// <summary>
    /// The events, plus a <c>ping</c> at the start and at every <see cref="PingInterval"/>: without bytes, the browser does
    /// not know the stream is open and a reverse proxy cuts it. No page listens to it.
    /// </summary>
    private static async IAsyncEnumerable<SseItem<string>> Items(EventStream stream, TimeProvider time, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        using var leaving = CancellationTokenSource.CreateLinkedTokenSource(ct);
        await using var events = stream.SubscribeAsync(leaving.Token).GetAsyncEnumerator(leaving.Token);
        using var timer = new PeriodicTimer(PingInterval, time);

        // Subscribes, so before the first ping: an event published once the client sees the stream open is not lost.
        var next = events.MoveNextAsync().AsTask();
        try
        {
            yield return new SseItem<string>("", "ping");

            var tick = timer.WaitForNextTickAsync(CancellationToken.None).AsTask();
            while (true)
            {
                if (await Task.WhenAny(next, tick) == tick)
                {
                    yield return new SseItem<string>("", "ping");
                    tick = timer.WaitForNextTickAsync(CancellationToken.None).AsTask();
                    continue;
                }

                if (!await next)
                {
                    yield break;
                }

                var serverEvent = events.Current;
                yield return new SseItem<string>(serverEvent.Payload, serverEvent.Type) { EventId = serverEvent.Id.ToString() };
                next = events.MoveNextAsync().AsTask();
            }
        }
        finally
        {
            // An enumerator cannot be disposed while it waits for its next item.
            await leaving.CancelAsync();
            await ((Task)next).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }
}
