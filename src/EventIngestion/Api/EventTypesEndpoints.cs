using System.Diagnostics.CodeAnalysis;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using SmartSentinelEye.EventIngestion.Api.Requests;
using SmartSentinelEye.EventIngestion.Application.Commands;
using SmartSentinelEye.EventIngestion.Application.Commands.Handlers;
using SmartSentinelEye.EventIngestion.Application.DTOs;
using SmartSentinelEye.EventIngestion.Application.Queries;
using SmartSentinelEye.EventIngestion.Application.Queries.Handlers;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.ServiceDefaults;
using SmartSentinelEye.ServiceDefaults.Authorization;
using SmartSentinelEye.ServiceDefaults.Idempotency;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.EventIngestion.Api;

/// <summary>
/// The event-type registry (spec 143, decision 018 — the first of its three
/// parts). Declares which event types a fab expects; nothing on the ingest
/// path reads it (FR-013).
/// </summary>
public static class EventTypesEndpoints
{
    /// <summary>Route identity an idempotency key is scoped to (ADR-0142).</summary>
    private const string RegisterEndpoint = "POST /event-types";

    public static IEndpointRouteBuilder MapEventTypesEndpoints(this IEndpointRouteBuilder app)
    {
        Ensure.That(app).IsNotNull();

        // No scope at the group level: the group carries two different scopes
        // (FR-010 write, FR-011 read), so each mapping declares its own
        // (plan.md §5; EndpointScopeDeclarationTests).
        var group = app.MapGroup("/event-types").WithTags("EventIngestion");

        MapRegisterEventType(group);
        MapListEventTypes(group);
        MapRetireEventType(group);

        return app;
    }

    private static void MapRegisterEventType(RouteGroupBuilder group)
    {
        group.MapPost("/", Register)
            .RequireAuthorization(Scope.Sse.Events.TypesWrite)
            .WithSummary(
                "Declare an event type the resolved fab expects. Omit fabId when you belong to "
                + "exactly one; name it when you belong to several (ADR-0114). Honours Idempotency-Key "
                + "(ADR-0142). A distinct write scope from event ingest, so an event source cannot "
                + "declare which event types are legitimate (FR-010). Also promotes that fab's held "
                + "rows of this kind from a declared discovery pair's quarantine (spec 317, #2325). "
                + "Required scope: sse.events.types.write")
            .Produces<Guid>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
    }

    private static void MapListEventTypes(RouteGroupBuilder group)
    {
        group.MapGet("/", List)
            .RequireAuthorization(Scope.Sse.Events.Read)
            .WithSummary(
                "List the registered event types of the fabs you hold. Retired entries are excluded. "
                + "Required scope: sse.events.read")
            .Produces<IReadOnlyList<RegisteredEventTypeDto>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden);
    }

    private static void MapRetireEventType(RouteGroupBuilder group)
    {
        group.MapDelete("/{kind}", Retire)
            .RequireAuthorization(Scope.Sse.Events.TypesWrite)
            .WithSummary(
                "Retire a registered event type, releasing its name for re-registration. Omit fabId "
                + "when you belong to exactly one; name it when you belong to several (ADR-0114) — a "
                + "multi-fab caller who names none is refused rather than having a fab guessed for "
                + "them. Requires If-Match with the version from GET /event-types. Required scope: "
                + "sse.events.types.write")
            .Produces<Guid>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired);
    }

    [SuppressMessage(
        "Major Code Smell",
        "S107:Methods should not have too many parameters",
        Justification = "ADR-0084 (2026-10-16 amendment): a route handler's parameters are its HTTP contract, "
            + "pinned by the route-table characterisation baseline; S107 does not apply to them.")]
    private static async Task<IResult> Register(
        [FromBody] RegisterEventTypeRequest body,
        [AsParameters] RegisterEventTypeServices services,
        HttpRequest request,
        ClaimsPrincipal user,
        [FromQuery] string? fabId,
        CancellationToken cancellationToken)
    {
        Ensure.That(body).IsNotNull();

        if (!BoundaryParse.TryParse(
            () => Kind.From(body.Kind),
            "EVENT_TYPE_INVALID_INPUT",
            out var kind,
            out var invalid))
        {
            return invalid;
        }

        if (!IdempotencyHeaders.TryRead(request, out var key, out var keyProblem))
        {
            return keyProblem;
        }

        var fabResolution =
            await EventIngestionFabResolution.ResolveWriteFabAsync(
                user, fabId ?? string.Empty, services.FabGuard, cancellationToken);
        if (fabResolution.IsFailure)
        {
            return fabResolution.Error;
        }

        var registeredBy = user.ToOperatorIdentifier();

        return await IdempotentRequest.ExecuteCreateAsync(
            new IdempotentExecution(
                RegisterScope(key, registeredBy, fabResolution.Value, body),
                services.Idempotency,
                services.Clock),
            _ => $"/event-types/{Uri.EscapeDataString(kind.Value)}",
            token => RegisterAsync(services.Handler, new RegisterEventTypeCommand(fabResolution.Value, kind, registeredBy), token),
            cancellationToken);
    }

    private static Option<IdempotencyScope> RegisterScope(
        Option<IdempotencyKey> key,
        OperatorIdentifier registeredBy,
        FabIdentifier fab,
        RegisterEventTypeRequest body) =>
        key.Map(supplied => IdempotencyScope.For(
            supplied,
            RegisterEndpoint,
            registeredBy.Value.ToString(),
            Option<string>.Some(fab.Value),
            IdempotencyFingerprint.Of(body)));

    private static async Task<Result<Guid, IResult>> RegisterAsync(
        RegisterEventTypeCommandHandler handler,
        RegisterEventTypeCommand command,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(command, cancellationToken);

        return result.Match(
            onSuccess: identifier => Result<Guid, IResult>.Success(identifier.Value),
            onFailure: error => Result<Guid, IResult>.Failure(error.ToProblem()));
    }

    /// <summary>
    /// Bundled with <c>[AsParameters]</c> so the handler keeps a readable
    /// signature (ADR-0084), mirroring <c>EventsEndpoints.IngestManualServices</c>.
    /// </summary>
    private sealed record RegisterEventTypeServices(
        [FromServices] IFabAuthorizationGuard FabGuard,
        [FromServices] RegisterEventTypeCommandHandler Handler,
        [FromServices] IIdempotencyStore Idempotency,
        [FromServices] TimeProvider Clock);

    private static async Task<IResult> List(
        [FromServices] IFabAuthorizationGuard fabGuard,
        ClaimsPrincipal user,
        [FromQuery] string? fabId,
        [FromServices] ListEventTypesQueryHandler handler,
        CancellationToken cancellationToken)
    {
        var fabsResolution =
            await EventIngestionFabResolution.ResolveReadFabsAsync(
                user, fabId ?? string.Empty, fabGuard, cancellationToken);
        if (fabsResolution.IsFailure)
        {
            return fabsResolution.Error;
        }

        var result =
            await handler.HandleAsync(new ListEventTypesQuery(fabsResolution.Value), cancellationToken);

        return result.Match<IResult>(
            onSuccess: Results.Ok,
            onFailure: error => error.ToProblem());
    }

    [SuppressMessage(
        "Major Code Smell",
        "S107:Methods should not have too many parameters",
        Justification = "ADR-0084 (2026-10-16 amendment): a route handler's parameters are its HTTP contract, "
            + "pinned by the route-table characterisation baseline; S107 does not apply to them.")]
    private static async Task<IResult> Retire(
        string kind,
        HttpRequest request,
        [FromServices] IFabAuthorizationGuard fabGuard,
        ClaimsPrincipal user,
        [FromQuery] string? fabId,
        [FromServices] RetireEventTypeCommandHandler handler,
        CancellationToken cancellationToken)
    {
        Kind parsed;
        try
        {
            parsed = Kind.From(kind);
        }
        catch (ArgumentException ex)
        {
            return Results.Problem(
                title: "EVENT_TYPE_INVALID_INPUT", detail: ex.Message,
                statusCode: StatusCodes.Status400BadRequest);
        }

        // Read before the row is looked up, deliberately (FR-006): looking the
        // row up first would make the 428-vs-404 choice an existence oracle for
        // kinds in fabs the caller cannot read.
        if (!ConcurrencyHeaders.TryReadExpectedVersion(request, out var expectedVersion, out var precondition))
        {
            return precondition;
        }

        var fabResolution =
            await EventIngestionFabResolution.ResolveWriteFabAsync(
                user, fabId ?? string.Empty, fabGuard, cancellationToken);
        if (fabResolution.IsFailure)
        {
            return fabResolution.Error;
        }

        var retiredBy = user.ToOperatorIdentifier();

        var result = await handler.HandleAsync(
            new RetireEventTypeCommand(fabResolution.Value, parsed, expectedVersion, retiredBy),
            cancellationToken);

        return result.Match<IResult>(
            onSuccess: identifier => Results.Ok(identifier.Value),
            onFailure: error => error.ToProblem());
    }
}
