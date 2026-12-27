using Microsoft.Extensions.Logging;
using SmartSentinelEye.Shared.Contracts.OverlayDesigner;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.SystemVariables.Application.Resolution;

namespace SmartSentinelEye.SystemVariables.Application.EventHandlers;

/// <summary>
/// Wolverine subscriber that drops the overlay from the reverse-index
/// as <see cref="IReverseIndex.TryRemoveOverlay"/> decides; an archive it
/// declines is logged and ignored. Once dropped, variable changes do not fan out to the
/// overlay until a new <c>OverlayRevisionPublishedV3</c> re-establishes its
/// references.
/// </summary>
public sealed class OverlayRevisionArchivedV1Handler(
    IReverseIndex reverseIndex,
    ILogger<OverlayRevisionArchivedV1Handler> logger)
{
    public Task Handle(OverlayRevisionArchivedV1 message, CancellationToken cancellationToken = default)
    {
        Ensure.That(message).IsNotNull();

        var (overlay, revisionNumber, _, _, _, publication) = message;
        if (!reverseIndex.TryRemoveOverlay(overlay, publication))
        {
            logger.ReverseIndexKeptOverlay(overlay, revisionNumber, publication);
            return Task.CompletedTask;
        }

        logger.ReverseIndexDroppedOverlay(overlay);
        return Task.CompletedTask;
    }
}
