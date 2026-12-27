using SmartSentinelEye.EventIngestion.Application.DTOs;
using SmartSentinelEye.ServiceDefaults.Authorization;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.EventIngestion.Api;

/// <summary>
/// Minimal-API endpoint group for EventIngestion (ADR-0070): the manual
/// and webhook write paths plus the read API. Handlers are split across
/// partial files — <c>EventsEndpoints.Writes.cs</c> and
/// <c>EventsEndpoints.Reads.cs</c>.
/// </summary>
public static partial class EventsEndpoints
{
    public static IEndpointRouteBuilder MapEventsEndpoints(this IEndpointRouteBuilder app)
    {
        Ensure.That(app).IsNotNull();

        var writes = app.MapGroup("/events").WithTags("Events");

        MapIngestManualEvent(writes);
        MapIngestWebhookEvent(writes);

        var reads = app.MapGroup("/events")
            .RequireAuthorization(Scope.Sse.Events.Read)
            .WithTags("EventsRead");

        MapListEvents(reads);
        MapGetEvent(reads);
        MapListDeadLetters(reads);

        return app;
    }

    private static void MapIngestManualEvent(RouteGroupBuilder writes)
    {
        // 403 became reachable with spec 018: the caller may name a fab they do
        // not hold, or hold none at all. 400 was already declared but now
        // covers a second cause — a multi-fab operator omitting fabId. Spec 013
        // shipped this wrong on one endpoint and it took a review to catch.
        writes.MapPost("/manual", IngestManual)
            .RequireAuthorization(Scope.Sse.Events.Write)
            .WithName("IngestManualEvent")
            .WithSummary(
                "Ingest an event into the resolved fab. Omit fabId when you belong to exactly one; "
                + "name it when you belong to several (ADR-0114). The fab is never taken from the "
                + "request unchecked (spec 018 FR-006). Stores the event before answering, so a 201 "
                + "means it is readable at the Location (spec 020 FR-001). A declared discovery "
                + "source's unregistered kind answers 202 and is held for review, not stored (spec "
                + "317, #2325). Required scope: sse.events.write")
            .Produces<Guid>(StatusCodes.Status201Created)
            .Produces(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            // 409 is the idempotency guard's, not the write's: this route inserts,
            // so the write itself conflicts with nothing — and a retry arriving
            // while the first request with the same Idempotency-Key is still
            // running normally waits for it and replays its 201. Only when that
            // first request outlives IdempotentRequest's ~5 s poll window is the
            // retry refused IDEMPOTENT_REQUEST_IN_PROGRESS (ADR-0142).
            .ProducesProblem(StatusCodes.Status409Conflict)
            // Spec 020: 429 still means overload, but the thing being bounded is
            // now the number of concurrent writes rather than a queue these
            // endpoints no longer use.
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            // Spec 019: the fab has no event storage yet — temporary by
            // construction. Spec 020 adds the other cause: the write itself
            // failed, so nothing was accepted and the caller can retry.
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            // Spec 302 (#2424/#2492): a key already bound to a different
            // manual event is refused rather than replayed.
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
    }

    private static void MapIngestWebhookEvent(RouteGroupBuilder writes)
    {
        writes.MapPost("/webhook/{integrationName}", IngestWebhook)
            .AllowAnonymous() // auth is the static bearer token, not OIDC
            .WithName("IngestWebhookEvent")
            .WithSummary(
                "Ingest an event delivered by a registered webhook integration. No OIDC scope: the "
                + "caller presents the integration's own Authorization: Bearer token and the handler "
                + "validates it — by default a SHA-256 match against the stored hash, or, once the "
                + "integration is rotated, a Keycloak JWT that must carry sse.events.write, an azp "
                + "matching the integration's client and the group /fabs/{fabId}. In both modes the "
                + "delivery's fabId must be the integration's own, and every refusal collapses to one "
                + "401 so the answer never reveals which integrations exist. A declared discovery "
                + "source's unregistered kind answers 202 and is held for review (spec 317, #2325). "
                + "An optional Idempotency-Key header stores a repeated delivery once and answers it alike.")
            .Produces<Guid>(StatusCodes.Status201Created)
            .Produces(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
    }

    private static void MapListEvents(RouteGroupBuilder reads)
    {
        reads.MapGet("/", ListEvents)
            .WithName("ListEvents")
            .WithSummary("List events from the fabs you hold. Required scope: sse.events.read")
            .Produces<EventPageDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden);
    }

    private static void MapGetEvent(RouteGroupBuilder reads)
    {
        reads.MapGet("/{eventId:guid}", GetEvent)
            .WithName("GetEvent")
            .WithSummary("Read one event by its identifier, within the fabs you hold. Required scope: sse.events.read")
            .Produces<EventDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status403Forbidden);
    }

    private static void MapListDeadLetters(RouteGroupBuilder reads)
    {
        reads.MapGet("/dead-letters", ListDeadLetters)
            .WithName("ListDeadLetters")
            .WithSummary(
                "List rejected or held deliveries from the fabs you hold. A delivery whose plant could "
                + "not be established from its address is returned to nobody (spec 018 FR-011). "
                + "Optional ?reason= (ParseFailure | Refused | UnknownEventType) and ?state= "
                + "(Held | Promoted) narrow the listing (spec 317, #2325, FR-008). "
                + "Required scope: sse.events.read")
            .Produces<IReadOnlyList<DeadLetterDto>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden);
    }
}
