using Microsoft.Extensions.Logging;
using SmartSentinelEye.Shared.Contracts.CameraCatalog;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.StreamDistribution.Application.Commands;
using SmartSentinelEye.StreamDistribution.Domain.Stream;

namespace SmartSentinelEye.StreamDistribution.Application.EventHandlers;

/// <summary>
/// Wolverine subscriber that translates the cross-context
/// <c>CameraRetiredV1</c> integration event into a
/// <see cref="RetireStreamCommand"/> (spec 028 FR-008). Mirrors
/// <see cref="CameraRegisteredIntegrationEventHandler"/>; the queue is
/// namespaced per ADR-0088's per-module queue isolation.
///
/// <para>
/// The fab is CameraCatalog's own, not a guess. It is used only when the
/// retirement arrives before the stream exists (ADR-0208).
/// </para>
/// </summary>
public sealed class CameraRetiredIntegrationEventHandler(
    ICommandHandler<RetireStreamCommand, Result<Option<StreamIdentifier>, RetireStreamError>> handler,
    ILogger<CameraRetiredIntegrationEventHandler> logger)
{
    public async Task Handle(CameraRetiredV1 message, CancellationToken cancellationToken = default)
    {
        Ensure.That(message).IsNotNull();

        var (cameraId, fab, _, _, retiredBy, _, url) = message;

        var camera = CameraIdentifier.From(cameraId);

        RetireStreamCommand command = new(
            camera,
            FabIdentifier.From(fab),
            url is null ? Option<string>.None : Option<string>.Some(url),
            OperatorIdentifier.From(retiredBy));

        var result =
            await handler.HandleAsync(command, cancellationToken);

        if (result.IsFailure)
        {
            // Throwing here would discard the announcement of a retirement that is already committed.
            logger.RetireAttemptFailed(camera, result.Error.Code, result.Error.Message);
        }
    }
}
