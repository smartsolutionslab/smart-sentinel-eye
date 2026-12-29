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
using SmartSentinelEye.EventIngestion.Domain.WebhookIntegration;
using SmartSentinelEye.ServiceDefaults;
using SmartSentinelEye.ServiceDefaults.Authorization;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.EventIngestion.Api;

/// <summary>
/// Admin-only endpoints for managing webhook integrations
/// (spec 006 FR-023 / FR-024 / FR-025).
/// </summary>
public static class WebhookIntegrationsEndpoints
{
    public static IEndpointRouteBuilder MapWebhookIntegrationsEndpoints(this IEndpointRouteBuilder app)
    {
        Ensure.That(app).IsNotNull();

        var group = app.MapGroup("/webhook-integrations")
            .RequireAuthorization(Scope.Sse.Webhooks.Write)
            .WithTags("EventIngestion");

        MapRegisterWebhookIntegration(group);
        MapListWebhookIntegrations(group);
        MapRevokeWebhookIntegration(group);

        return app;
    }

    private static void MapRegisterWebhookIntegration(RouteGroupBuilder group)
    {
        // 403 became reachable when the registry became fab-owned (#1545): the
        // caller may name a fab they do not hold, or hold none at all. 400 now
        // also covers a multi-fab admin registering without naming one.
        group.MapPost("/", Register)
            .WithSummary(
                "Register a webhook integration for the resolved fab. Omit fabId when you belong "
                + "to exactly one; name it when you belong to several (ADR-0114). The integration's "
                + "fab decides which plant its deliveries may name. Required scope: sse.webhooks.write")
            .Produces<RegisteredWebhookResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static void MapListWebhookIntegrations(RouteGroupBuilder group)
    {
        group.MapGet("/", List)
            .WithSummary("List the webhook integrations of the fabs you hold. Required scope: sse.webhooks.write")
            .Produces<IReadOnlyList<WebhookIntegrationDto>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden);
    }

    private static void MapRevokeWebhookIntegration(RouteGroupBuilder group)
    {
        group.MapDelete("/{name}", Revoke)
            .WithSummary(
                "Revoke a webhook integration. Requires If-Match with the version from "
                + "GET /webhook-integrations. Required scope: sse.webhooks.write")
            .Produces<Guid>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired);
    }

    private static async Task<IResult> Register(
        [FromBody] RegisterWebhookIntegrationRequest body,
        [FromServices] IFabAuthorizationGuard fabGuard,
        ClaimsPrincipal user,
        [FromQuery] string? fabId,
        [FromServices] RegisterWebhookIntegrationCommandHandler handler,
        CancellationToken cancellationToken)
    {
        Ensure.That(body).IsNotNull();

        if (!BoundaryParse.TryParse(
            () => (WebhookIntegrationName.From(body.Name), Kind.From(body.DefaultKind)),
            "WEBHOOK_INVALID_INPUT",
            out var parsed,
            out var invalid))
        {
            return invalid;
        }

        var (name, defaultKind) = parsed;

        // The integration's plant is the registering operator's, resolved the
        // same way the manual write resolves an event's (#1545). It decides
        // which plant the integration's deliveries may name, so it is a write
        // resolution rather than a read: a multi-fab admin must choose.
        var fabResolution =
            await EventIngestionFabResolution.ResolveWriteFabAsync(
                user, fabId ?? string.Empty, fabGuard, cancellationToken);
        if (fabResolution.IsFailure)
        {
            return fabResolution.Error;
        }

        var fab = fabResolution.Value;
        var registeredBy = user.ToOperatorIdentifier();

        var result =
            await handler.HandleAsync(
                new RegisterWebhookIntegrationCommand(name, fab, defaultKind, registeredBy),
                cancellationToken);

        return result.Match<IResult>(
            onSuccess: registration => Results.Created(
                $"/webhook-integrations/{name.Value}",
                new RegisteredWebhookResponse(registration.Identifier.Value, name.Value, registration.PlainToken)),
            onFailure: error => error.ToProblem());
    }

    private static async Task<IResult> List(
        [FromServices] IFabAuthorizationGuard fabGuard,
        ClaimsPrincipal user,
        [FromQuery] string? fabId,
        [FromQuery] bool? includeRevoked,
        [FromServices] ListWebhookIntegrationsQueryHandler handler,
        CancellationToken cancellationToken)
    {
        var fabsResolution =
            await EventIngestionFabResolution.ResolveReadFabsAsync(
                user, fabId ?? string.Empty, fabGuard, cancellationToken);
        if (fabsResolution.IsFailure)
        {
            return fabsResolution.Error;
        }

        var fabs = fabsResolution.Value;

        var result =
            await handler.HandleAsync(
                new ListWebhookIntegrationsQuery(fabs, includeRevoked ?? false),
                cancellationToken);

        return result.Match<IResult>(
            onSuccess: Results.Ok,
            onFailure: error => error.ToProblem());
    }

    [SuppressMessage(
        "Major Code Smell",
        "S107:Methods should not have too many parameters",
        Justification = "ADR-0084 (2026-10-16 amendment): a route handler's parameters are its HTTP contract, "
            + "pinned by the route-table characterisation baseline; S107 does not apply to them.")]
    private static async Task<IResult> Revoke(
        string name,
        HttpRequest request,
        [FromServices] IFabAuthorizationGuard fabGuard,
        ClaimsPrincipal user,
        [FromQuery] string? fabId,
        [FromServices] RevokeWebhookIntegrationCommandHandler handler,
        CancellationToken cancellationToken)
    {
        WebhookIntegrationName parsed;
        try
        {
            parsed = WebhookIntegrationName.From(name);
        }
        catch (ArgumentException ex)
        {
            return Results.Problem(
                title: "WEBHOOK_INVALID_INPUT", detail: ex.Message,
                statusCode: StatusCodes.Status400BadRequest);
        }

        if (!ConcurrencyHeaders.TryReadExpectedVersion(request, out var expectedVersion, out var precondition))
        {
            return precondition;
        }

        var fabsResolution =
            await EventIngestionFabResolution.ResolveReadFabsAsync(
                user, fabId ?? string.Empty, fabGuard, cancellationToken);
        if (fabsResolution.IsFailure)
        {
            return fabsResolution.Error;
        }

        var fabs = fabsResolution.Value;
        var revokedBy = user.ToOperatorIdentifier();

        var result =
            await handler.HandleAsync(
                new RevokeWebhookIntegrationCommand(fabs, parsed, expectedVersion, revokedBy),
                cancellationToken);

        return result.Match<IResult>(
            onSuccess: identifier => Results.Ok(identifier.Value),
            onFailure: error => error.ToProblem());
    }

    public sealed record RegisteredWebhookResponse(Guid Identifier, string Name, string Token);
}
