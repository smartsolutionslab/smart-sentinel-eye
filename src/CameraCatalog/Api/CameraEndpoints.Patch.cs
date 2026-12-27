using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Mvc;
using SmartSentinelEye.CameraCatalog.Api.Requests;
using SmartSentinelEye.CameraCatalog.Application.Commands;
using SmartSentinelEye.CameraCatalog.Application.Commands.Handlers;
using SmartSentinelEye.CameraCatalog.Domain.Camera;
using SmartSentinelEye.ServiceDefaults;
using SmartSentinelEye.ServiceDefaults.Authorization;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.CameraCatalog.Api;

public static partial class CameraEndpoints
{
    [SuppressMessage(
        "Major Code Smell",
        "S107:Methods should not have too many parameters",
        Justification = "ADR-0084 (2026-10-16 amendment): a route handler's parameters are its HTTP contract, "
            + "pinned by the route-table characterisation baseline; S107 does not apply to them.")]
    private static async Task<IResult> Patch(
        [FromRoute] Guid camera,
        [FromBody] PatchCameraRequest request,
        [FromServices] ChangeCameraAddressCommandHandler addressHandler,
        [FromServices] RenameCameraCommandHandler renameHandler,
        [FromServices] ChangeCameraConfigurationCommandHandler configurationHandler,
        [FromServices] IFabAuthorizationGuard fabGuard,
        HttpContext httpContext,
        CancellationToken cancellationToken,
        [FromQuery] string fabId = "")
    {
        Ensure.That(request).IsNotNull();

        // Fab first, before If-Match or the body is read: answering 428 or 400 for another
        // fab's camera would confirm it exists. The cheap checks must stay below this.
        var fabResolution = await ResolveWriteFabAsync(httpContext.User, fabId, fabGuard, cancellationToken);
        if (fabResolution.IsFailure)
        {
            return fabResolution.Error;
        }

        var fab = fabResolution.Value;

        if (!ConcurrencyHeaders.TryReadExpectedVersion(httpContext.Request, out var expectedVersion, out var precondition))
        {
            return precondition;
        }

        var changingAddress = !string.IsNullOrWhiteSpace(request.RtspUrl);
        var changingName = !string.IsNullOrWhiteSpace(request.Name);

        if (!changingAddress && !changingName)
        {
            return Results.Problem(
                title: "CAMERA_INVALID_REQUEST",
                detail: "Send either rtspUrl or name.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        if (!TryParseCamera(camera, out var identifier, out var problem))
        {
            return problem;
        }

        PatchTarget target = new(fab, identifier, expectedVersion, httpContext.User.ToOperatorIdentifier());

        PatchHandlers handlers = new(addressHandler, renameHandler, configurationHandler);

        return await ApplyPatchAsync(request, target, handlers, cancellationToken);
    }

    private static Task<IResult> ApplyPatchAsync(
        PatchCameraRequest request,
        PatchTarget target,
        PatchHandlers handlers,
        CancellationToken cancellationToken)
    {
        var (fab, identifier, expectedVersion, actor) = target;

        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return PatchAttributeAsync(
                () => RtspUrl.From(request.RtspUrl),
                url => handlers.Address.HandleAsync(
                    new ChangeCameraAddressCommand(fab, identifier, url, expectedVersion, actor), cancellationToken));
        }

        if (string.IsNullOrWhiteSpace(request.RtspUrl))
        {
            return PatchAttributeAsync(
                () => CameraName.From(request.Name),
                name => handlers.Rename.HandleAsync(
                    new RenameCameraCommand(fab, identifier, name, expectedVersion, actor), cancellationToken));
        }

        return PatchAttributeAsync(
            () => (Name: CameraName.From(request.Name), Url: RtspUrl.From(request.RtspUrl)),
            edit => handlers.Configuration.HandleAsync(
                new ChangeCameraConfigurationCommand(fab, identifier, edit.Name, edit.Url, expectedVersion, actor),
                cancellationToken));
    }

    private sealed record PatchTarget(
        FabIdentifier Fab,
        CameraIdentifier Camera,
        int ExpectedVersion,
        OperatorIdentifier Actor);

    private sealed record PatchHandlers(
        ChangeCameraAddressCommandHandler Address,
        RenameCameraCommandHandler Rename,
        ChangeCameraConfigurationCommandHandler Configuration);

    private static async Task<IResult> PatchAttributeAsync<TValue, TError>(
        Func<TValue> parse,
        Func<TValue, Task<Result<CameraIdentifier, TError>>> apply)
        where TError : ApiError
    {
        if (!BoundaryParse.TryParse(parse, "CAMERA_INVALID_REQUEST", out var value, out var problem))
        {
            return problem;
        }

        var result = await apply(value);

        // 204: the camera is now as asked, and there is nothing to read back.
        return result.Match<IResult>(
            onSuccess: _ => Results.NoContent(),
            onFailure: error => error.ToProblem());
    }
}
