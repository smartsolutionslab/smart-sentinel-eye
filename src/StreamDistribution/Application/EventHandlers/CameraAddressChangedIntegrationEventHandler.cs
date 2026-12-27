using Microsoft.Extensions.Logging;
using SmartSentinelEye.Shared.Contracts.CameraCatalog;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.StreamDistribution.Application.Commands;
using SmartSentinelEye.StreamDistribution.Domain.Stream;

namespace SmartSentinelEye.StreamDistribution.Application.EventHandlers;

/// <summary>
/// Wolverine subscriber translating the cross-context
/// <c>CameraAddressChangedV1</c> into a <see cref="RepointStreamCommand"/>
/// (spec 029 FR-013). Mirrors
/// <see cref="CameraRetiredIntegrationEventHandler"/>; the queue is namespaced
/// per ADR-0088's per-module queue isolation.
/// </summary>
/// <remarks>
/// The fab is CameraCatalog's own, not a guess. It is used only when the change
/// arrives before the stream exists (ADR-0208).
/// </remarks>
public sealed class CameraAddressChangedIntegrationEventHandler(
    ICommandHandler<RepointStreamCommand, Result<Option<StreamIdentifier>, RepointStreamError>> handler,
    ILogger<CameraAddressChangedIntegrationEventHandler> logger)
{
    public async Task Handle(CameraAddressChangedV1 message, CancellationToken cancellationToken = default)
    {
        Ensure.That(message).IsNotNull();

        var (cameraId, fab, _, url, changedAt, changedBy, _, previousVersion) = message;

        var camera = CameraIdentifier.From(cameraId);
        var cameraVersion = previousVersion is { } version
            ? Option<SourceCameraVersion>.Some(SourceCameraVersion.From(version))
            : Option<SourceCameraVersion>.None;

        var repointStreamCommand =
            new RepointStreamCommand(
                camera,
                url,
                SourceChangedAt.From(changedAt),
                cameraVersion,
                FabIdentifier.From(fab),
                OperatorIdentifier.From(changedBy));

        var result = await handler.HandleAsync(repointStreamCommand, cancellationToken);

        if (result.IsFailure)
        {
            logger.RepointAttemptFailed(camera, result.Error.Code, result.Error.Message);

            // Throwing fails the message in Wolverine, which sends it to the
            // error queue. An invalid source is not transient. It can occur for
            // an event published before CameraCatalog began refusing a raw @
            // after the authority, an address this context now rejects too —
            // worth surfacing loudly rather than swallowing.
            throw new InvalidOperationException(
                $"RepointStreamCommand failed for camera {camera}: {result.Error.Code}");
        }
    }
}
