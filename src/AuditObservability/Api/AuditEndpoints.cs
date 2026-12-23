using System.Diagnostics.CodeAnalysis;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using SmartSentinelEye.AuditObservability.Application.DTOs;
using SmartSentinelEye.AuditObservability.Application.Queries;
using SmartSentinelEye.AuditObservability.Application.Queries.Handlers;
using SmartSentinelEye.AuditObservability.Domain.AuditEvent;
using SmartSentinelEye.ServiceDefaults;
using SmartSentinelEye.ServiceDefaults.Authorization;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.AuditObservability.Api;

/// <summary>
/// HTTP read API for AuditObservability (spec 009 FR-008 / 009 /
/// 010). Every endpoint is gated by <c>sse.audit.read</c>; the
/// per-fab + per-resource endpoints additionally run the shared
/// fab guard from <c>ServiceDefaults</c> (spec 008 FR-019).
/// </summary>
public static class AuditEndpoints
{
    public const string GroupClaimType = DefaultFabAuthorizationGuard.GroupClaimType;
    public const string FabGroupPrefix = DefaultFabAuthorizationGuard.FabGroupPrefix;

    public static IEndpointRouteBuilder MapAuditEndpoints(this IEndpointRouteBuilder app)
    {
        Ensure.That(app).IsNotNull();

        var group = app.MapGroup("/audit")
            .RequireAuthorization(Scope.Sse.Audit.Read)
            .WithTags("Audit");

        group.MapGet("/", Search)
            .WithName("SearchAudit")
            .WithSummary("Cross-cutting audit search. Required scope: sse.audit.read")
            .Produces<AuditPageDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapGet("/{resourceKind}/{resourceIdentifier}", GetTimeline)
            .WithName("GetResourceAuditTimeline")
            .WithSummary("Per-resource audit timeline. Required scope: sse.audit.read")
            .Produces<AuditPageDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapGet("/{auditIdentifier:guid}", GetSingle)
            .WithName("GetAuditEvent")
            .WithSummary("Single audit row + full payload. Required scope: sse.audit.read")
            .Produces<AuditRowDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }

    [SuppressMessage(
        "Major Code Smell",
        "S107:Methods should not have too many parameters",
        Justification = "ADR-0084 (2026-10-16 amendment): a route handler's parameters are its HTTP contract, "
            + "pinned by the route-table characterisation baseline; S107 does not apply to them.")]
    private static async Task<IResult> Search(
        [FromQuery] string? fabId,
        [FromQuery] Guid? actor,
        [FromQuery] string? actorUsername,
        [FromQuery] string? eventKind,
        [FromQuery] string? resourceKind,
        [FromQuery] string? resourceIdentifier,
        [FromQuery] DateTimeOffset? since,
        [FromQuery] DateTimeOffset? until,
        [FromQuery] int? pageSize,
        [FromQuery] string? cursor,
        [FromServices] IFabAuthorizationGuard fabGuard,
        [FromServices] SearchAuditQueryHandler handler,
        ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        // Parsed ahead of the guard, mirroring GetTimeline (spec 215 / #2507):
        // the guard needs a well-formed value to authorize against, and a
        // syntactically malformed fab is a client error (400
        // AUDIT_INVALID_INPUT), not an authorization refusal (403). A blank
        // fabId means "no fab named", the same as an omitted one.
        FabIdentifier? parsedFab = null;
        if (!string.IsNullOrWhiteSpace(fabId))
        {
            if (!BoundaryParse.TryParse(
                () => FabIdentifier.From(fabId),
                "AUDIT_INVALID_INPUT",
                out var parsed,
                out var fabProblem))
            {
                return fabProblem;
            }

            parsedFab = parsed;
            await fabGuard.EnsureAccessAsync(user, parsed.Value, cancellationToken);
        }

        // Behind the guard, as in GetTimeline: a caller refused a fab must not learn whether its filters were well-formed.
        if (TryRefuseFilters(actor, eventKind, resourceIdentifier, out var filterProblem))
        {
            return filterProblem;
        }

        var callerFabs = FabClaims.AssignedFabs(user);

        SearchAuditQuery query = new(
            Fab: parsedFab?.Value,
            CallerFabs: callerFabs,
            Actor: actor,
            ActorUsername: actorUsername,
            EventKind: eventKind,
            ResourceKind: resourceKind,
            ResourceIdentifier: resourceIdentifier,
            Since: since,
            Until: until,
            PageSize: pageSize ?? 0,
            Cursor: cursor);
        var result = await handler.HandleAsync(query, cancellationToken);

        return result.Match<IResult>(onSuccess: Results.Ok, onFailure: error => error.ToProblem());
    }

    private static bool TryRefuseFilters(
        Guid? actor,
        string? eventKind,
        string? resourceIdentifier,
        [NotNullWhen(true)] out IResult? problem) =>
        IsRefused(actor, value => ActorIdentifier.From(value!.Value), out problem)
        || IsRefused(eventKind, value => EventKind.From(value!), out problem)
        || IsRefused(resourceIdentifier, value => ResourceIdentifier.From(value!), out problem);

    private static bool IsRefused<TRaw, TValue>(
        TRaw? raw,
        Func<TRaw?, TValue> parse,
        [NotNullWhen(true)] out IResult? problem)
    {
        problem = null;
        return raw is not null && !BoundaryParse.TryParse(() => parse(raw), "AUDIT_INVALID_INPUT", out _, out problem);
    }

    [SuppressMessage(
        "Major Code Smell",
        "S107:Methods should not have too many parameters",
        Justification = "ADR-0084 (2026-10-16 amendment): a route handler's parameters are its HTTP contract, "
            + "pinned by the route-table characterisation baseline; S107 does not apply to them.")]
    private static async Task<IResult> GetTimeline(
        string resourceKind,
        string resourceIdentifier,
        [FromQuery] string fabId,
        [FromQuery] DateTimeOffset? since,
        [FromQuery] DateTimeOffset? until,
        [FromQuery] int? pageSize,
        [FromQuery] string? cursor,
        [FromServices] IFabAuthorizationGuard fabGuard,
        [FromServices] GetResourceTimelineQueryHandler handler,
        ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        // Parsed here rather than in the handler, which called From unguarded: a
        // malformed route or query value threw ArgumentException and surfaced as a
        // 500. Malformed input from a caller is a client error (ADR-0139, FR-020).
        // ResourceKind stays a string: the handler already answers an unknown kind
        // with AUDIT_TIMELINE_UNKNOWN_RESOURCE_KIND, and that code is part of the
        // contract. These two had no guard at all. The fab is parsed ahead of the
        // guard — and the resource identifier only behind it — because the guard
        // must see a well-formed value to authorize against, while a caller
        // refused a fab must not learn whether their resource identifier was
        // well-formed too (spec 215 SC-5).
        if (!BoundaryParse.TryParse(
            () => FabIdentifier.From(fabId),
            "AUDIT_INVALID_INPUT",
            out var parsedFab,
            out var fabProblem))
        {
            return fabProblem;
        }

        await fabGuard.EnsureAccessAsync(user, parsedFab.Value, cancellationToken);

        if (!BoundaryParse.TryParse(
            () => ResourceIdentifier.From(resourceIdentifier),
            "AUDIT_INVALID_INPUT",
            out var parsedResourceIdentifier,
            out var resourceProblem))
        {
            return resourceProblem;
        }

        var result = await handler.HandleAsync(
            new GetResourceTimelineQuery(
                ResourceKind: resourceKind,
                ResourceIdentifier: parsedResourceIdentifier,
                Fab: parsedFab,
                Since: since,
                Until: until,
                PageSize: pageSize ?? 0,
                Cursor: cursor),
            cancellationToken);

        return result.Match<IResult>(onSuccess: Results.Ok, onFailure: error => error.ToProblem());
    }

    private static async Task<IResult> GetSingle(
        Guid auditIdentifier,
        [FromServices] GetAuditEventQueryHandler handler,
        ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        // An empty Guid cannot identify a row, so it is refused here rather than
        // reaching the query as one (ADR-0139, FR-020).
        AuditEventIdentifier parsedIdentifier;
        try
        {
            parsedIdentifier = AuditEventIdentifier.From(auditIdentifier);
        }
        catch (ArgumentException ex)
        {
            return Results.Problem(
                title: "AUDIT_INVALID_INPUT", detail: ex.Message,
                statusCode: StatusCodes.Status400BadRequest);
        }

        var callerFabs = FabClaims.AssignedFabs(user);
        GetAuditEventQuery query = new(parsedIdentifier, callerFabs);
        var result = await handler.HandleAsync(query, cancellationToken);

        if (result.IsFailure)
        {
            return Results.Problem(
                title: result.Error.Code, detail: result.Error.Message,
                statusCode: (int)result.Error.Status);
        }

        return Results.Ok(result.Value);
    }

}
