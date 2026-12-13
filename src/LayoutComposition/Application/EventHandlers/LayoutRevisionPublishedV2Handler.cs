using Microsoft.Extensions.Logging;
using SmartSentinelEye.LayoutComposition.Domain.Layout;
using SmartSentinelEye.Shared.Contracts.LayoutComposition;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.LayoutComposition.Application.EventHandlers;

/// <summary>
/// Sends the hub frame for a published revision. It runs only after the outbox
/// releases the message, so a frame never announces a write that did not commit.
/// </summary>
public sealed class LayoutRevisionPublishedV2Handler(
    ILayoutLifecycleBroadcaster broadcaster,
    ILogger<LayoutRevisionPublishedV2Handler> logger)
{
    public async Task Handle(LayoutRevisionPublishedV2 message, CancellationToken cancellationToken)
    {
        Ensure.That(message).IsNotNull();

        var (layout, revisionNumber, name, _, _, _, publishedAt, _, metadata) = message;

        if (string.IsNullOrWhiteSpace(metadata.Fab))
        {
            logger.LayoutRevisionPublishedWithoutFab(layout, revisionNumber);

            return;
        }

        await broadcaster.PublishedAsync(
            new LayoutRevisionPublishedNotification(
                FabIdentifier.From(metadata.Fab),
                LayoutIdentifier.From(layout),
                LayoutRevisionNumber.From(revisionNumber),
                LayoutName.From(name),
                publishedAt),
            cancellationToken);

        logger.BroadcastLayoutRevisionPublished(layout, revisionNumber);
    }
}
