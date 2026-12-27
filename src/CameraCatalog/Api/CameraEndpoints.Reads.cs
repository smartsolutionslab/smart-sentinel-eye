using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Mvc;
using SmartSentinelEye.CameraCatalog.Application.Queries;
using SmartSentinelEye.CameraCatalog.Application.Queries.Handlers;
using SmartSentinelEye.CameraCatalog.Domain.Camera;
using SmartSentinelEye.ServiceDefaults;
using SmartSentinelEye.ServiceDefaults.Authorization;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.CameraCatalog.Api;

/// <summary>Read handlers for <see cref="CameraEndpoints"/>.</summary>
public static partial class CameraEndpoints
{
    [SuppressMessage(
        "Major Code Smell",
        "S107:Methods should not have too many parameters",
        Justification = "ADR-0084 (2026-10-16 amendment): a route handler's parameters are its HTTP contract, "
            + "pinned by the route-table characterisation baseline; S107 does not apply to them.")]
    private static async Task<IResult> Get(
        [FromRoute] Guid camera,
        [FromServices] GetCameraQueryHandler handler,
        [FromServices] IFabAuthorizationGuard fabGuard,
        System.Security.Claims.ClaimsPrincipal user,
        HttpResponse response,
        CancellationToken cancellationToken,
        [FromQuery] string fabId = "")
    {
        // Fab first, before anything else is evaluated (FR-007). Nothing about
        // the camera is looked at until the caller's fabs are known, so a
        // refusal cannot be shaped by whether the camera happens to exist.
        var fabsResolution =
            await ResolveReadFabsAsync(user, fabId, fabGuard, cancellationToken);
        if (fabsResolution.IsFailure)
        {
            return fabsResolution.Error;
        }

        var fabs = fabsResolution.Value;

        if (!TryParseCamera(camera, out var identifier, out var problem))
        {
            return problem;
        }

        GetCameraQuery query = new(fabs, identifier);

        var result =
            await handler.HandleAsync(query, cancellationToken);

        return result.Match<IResult>(
            onSuccess: found =>
            {
                // The version the caller must echo back in If-Match (ADR-0113).
                response.Headers.ETag = ConcurrencyHeaders.ETag(found.Version);

                return Results.Ok(found);
            },
            onFailure: error => error.ToProblem());
    }

    [SuppressMessage(
        "Major Code Smell",
        "S107:Methods should not have too many parameters",
        Justification = "ADR-0084 (2026-10-16 amendment): a route handler's parameters are its HTTP contract, "
            + "pinned by the route-table characterisation baseline; S107 does not apply to them.")]
    private static async Task<IResult> GetAddress(
        [FromRoute] Guid camera,
        [FromServices] GetCameraAddressQueryHandler handler,
        [FromServices] IFabAuthorizationGuard fabGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken,
        [FromQuery] string fabId = "")
    {
        // Fab first, as in Get: the lookup is shaped by the resolved fab, so a refusal cannot depend on
        // whether the camera exists.
        var fabResolution =
            await ResolveWriteFabAsync(httpContext.User, fabId, fabGuard, cancellationToken);
        if (fabResolution.IsFailure)
        {
            return fabResolution.Error;
        }

        if (!TryParseCamera(camera, out var identifier, out var problem))
        {
            return problem;
        }

        GetCameraAddressQuery query = new(
            fabResolution.Value,
            identifier,
            httpContext.User.ToOperatorIdentifier());

        var result =
            await handler.HandleAsync(query, cancellationToken);

        return result.Match<IResult>(
            onSuccess: found =>
            {
                httpContext.Response.Headers.ETag = ConcurrencyHeaders.ETag(found.Version);
                httpContext.Response.Headers.CacheControl = "no-store";

                return Results.Ok(found);
            },
            onFailure: error => error.ToProblem());
    }

    [SuppressMessage(
        "Major Code Smell",
        "S107:Methods should not have too many parameters",
        Justification = "ADR-0084 (2026-10-16 amendment): a route handler's parameters are its HTTP contract, "
            + "pinned by the route-table characterisation baseline; S107 does not apply to them.")]
    private static async Task<IResult> List(
        [FromServices] ListCamerasQueryHandler handler,
        [FromServices] IFabAuthorizationGuard fabGuard,
        System.Security.Claims.ClaimsPrincipal user,
        CancellationToken cancellationToken,
        [FromQuery] string fabId = "",
        [FromQuery] string? sort = null,
        [FromQuery] string? order = null,
        [FromQuery] int? offset = null,
        [FromQuery] int? limit = null,
        [FromQuery] bool includeRetired = false,
        // Spec 055. Optional, and a fragment matching nothing is an empty page
        // rather than a failure: "no camera is called that" is an answer, not an
        // error, and an operator needs to tell it from a request they got wrong.
        [FromQuery] string? name = null)
    {
        var fabsResolution =
            await ResolveReadFabsAsync(user, fabId, fabGuard, cancellationToken);
        if (fabsResolution.IsFailure)
        {
            return fabsResolution.Error;
        }

        var fabs = fabsResolution.Value;

        // PostgreSQL cannot compare against a text holding U+0000.
        if (name?.Contains('\0') == true)
        {
            return Results.Problem(
                title: "CAMERA_INVALID_REQUEST", detail: "name must not contain the null character.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        ListCamerasQuery query = new(
            Fabs: fabs,
            Sort: sort ?? ListCamerasDefaults.DefaultSort,
            Order: order ?? ListCamerasDefaults.DefaultOrder,
            Offset: offset ?? ListCamerasDefaults.DefaultOffset,
            Limit: limit ?? ListCamerasDefaults.DefaultLimit,
            IncludeRetired: includeRetired,
            NameFragment: name);

        var result =
            await handler.HandleAsync(query, cancellationToken);

        return result.Match<IResult>(
            onSuccess: Results.Ok,
            onFailure: error => error.ToProblem());
    }

    /// <summary>
    /// The fabs a read may span. Unlike a write, nothing has to be chosen: a
    /// multi-fab caller listing sees all of theirs (FR-005).
    /// </summary>
    private static async Task<Result<IReadOnlyList<FabIdentifier>, IResult>> ResolveReadFabsAsync(
        System.Security.Claims.ClaimsPrincipal user,
        string fabId,
        IFabAuthorizationGuard fabGuard,
        CancellationToken cancellationToken)
    {
        var resolved =
            await FabResolution.ResolveForReadAsync(user, fabId, fabGuard, cancellationToken);

        return FabResolution.ParseUsable(resolved, FabIdentifier.From, "CAMERA_FAB_REQUIRED");
    }
}
