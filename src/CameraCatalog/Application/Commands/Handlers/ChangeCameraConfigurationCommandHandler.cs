using Microsoft.Extensions.Logging;
using SmartSentinelEye.CameraCatalog.Domain.Camera;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.CameraCatalog.Application.Commands.Handlers;

public sealed class ChangeCameraConfigurationCommandHandler(
    ICameraRepository cameras,
    IClock clock,
    ILogger<ChangeCameraConfigurationCommandHandler> logger)
    : ICommandHandler<ChangeCameraConfigurationCommand, Result<CameraIdentifier, ChangeCameraConfigurationError>>
{
    public async Task<Result<CameraIdentifier, ChangeCameraConfigurationError>> HandleAsync(
        ChangeCameraConfigurationCommand command,
        CancellationToken cancellationToken)
    {
        Ensure.That(command).IsNotNull();

        var (fab, camera, name, url, _, changedBy) = command;

        var found = await cameras.GetWithinFabAsync(fab, camera, cancellationToken);

        if (!found.HasValue)
        {
            logger.RejectedCameraConfigurationNotFound(camera);
            return Failure(ChangeCameraConfigurationFailures.CameraNotFound(camera.Value));
        }

        var changing = found.Value;

        var refusal = await RefuseStaleVersionOrTakenNameAsync(changing, command, cancellationToken);
        if (refusal.HasValue)
        {
            return Failure(refusal.Value);
        }

        // A retired camera is refused by the first call, so neither field is applied.
        try
        {
            changing.Rename(name, changedBy, clock);
            changing.ChangeAddress(url, changedBy, clock);
        }
        catch (InvalidOperationException)
        {
            return Failure(ChangeCameraConfigurationFailures.CameraRetired(camera.Value));
        }

        // One save: one version bump, and both announcements commit with the row.
        await cameras.SaveAsync(cancellationToken);

        logger.ChangedCameraConfiguration(changing.Id, changing.Name, UrlRedaction.ToOrigin(changing.Url.Value));

        return Success(changing.Id);
    }

    private async Task<Option<ChangeCameraConfigurationError>> RefuseStaleVersionOrTakenNameAsync(
        Camera changing,
        ChangeCameraConfigurationCommand command,
        CancellationToken cancellationToken)
    {
        var (fab, camera, name, _, expectedVersion, _) = command;

        if (changing.Version != expectedVersion)
        {
            logger.RejectedCameraConfigurationStaleVersion(camera, expectedVersion, changing.Version);
            return Option<ChangeCameraConfigurationError>.Some(
                ChangeCameraConfigurationFailures.VersionStale(camera.Value, expectedVersion, changing.Version));
        }

        // Excluding itself, or a case-only rename finds its own name taken (ADR-0120).
        var taken = await cameras.ExistsByNameAsync(
            fab, name, Option<CameraIdentifier>.Some(camera), cancellationToken);

        if (taken)
        {
            logger.RejectedCameraConfigurationNameTaken(camera, name);
            return Option<ChangeCameraConfigurationError>.Some(
                ChangeCameraConfigurationFailures.NameTaken(name.Value, fab.Value));
        }

        return Option<ChangeCameraConfigurationError>.None;
    }
}
