using Microsoft.Extensions.Logging;
using SmartSentinelEye.LayoutComposition.Domain.Layout;
using SmartSentinelEye.Shared.Contracts.LayoutComposition;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.LayoutComposition.Application.EventHandlers;

/// <summary>
/// Sends the hub frame for an archived revision. It runs only after the outbox
/// releases the message, so a frame never announces a write that did not commit.
/// Frames carry no ordering guarantee, within a type or between Archived and Published.
/// </summary>
public sealed class LayoutRevisionArchivedV1Handler(
    ILayoutLifecycleBroadcaster broadcaster,
    ILogger<LayoutRevisionArchivedV1Handler> logger)
{
    public async Task Handle(LayoutRevisionArchivedV1 message, CancellationToken cancellationToken)
    {
        Ensure.That(message).IsNotNull();

        var (layout, revisionNumber, archivedAt, _, metadata) = message;

        if (string.IsNullOrWhiteSpace(metadata.Fab))
        {
            logger.LayoutRevisionArchivedWithoutFab(layout, revisionNumber);

            return;
        }

        await broadcaster.ArchivedAsync(
            new LayoutRevisionArchivedNotification(
                FabIdentifier.From(metadata.Fab),
                LayoutIdentifier.From(layout),
                LayoutRevisionNumber.From(revisionNumber),
                archivedAt),
            cancellationToken);

        logger.BroadcastLayoutRevisionArchived(layout, revisionNumber);
    }
}
