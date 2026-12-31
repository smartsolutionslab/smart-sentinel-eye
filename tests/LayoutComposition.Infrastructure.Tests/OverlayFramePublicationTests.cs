using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using SmartSentinelEye.LayoutComposition.Domain.Layout;
using SmartSentinelEye.LayoutComposition.Infrastructure.Broadcasting;

namespace SmartSentinelEye.LayoutComposition.Infrastructure.Tests;

public class OverlayFramePublicationTests
{
    private static readonly FabIdentifier Munich = FabIdentifier.From("munich");

    private readonly Mock<ILayoutLifecycleClient> wall = new();

    [Fact]
    public async Task The_published_frame_names_the_publication_that_began()
    {
        OverlayLifecyclePublishedNotification notification = new(
            [Munich], Guid.CreateVersion7(), 1, "Line 1", [], DateTimeOffset.UnixEpoch, Publication: 2);

        await Broadcaster().OverlayPublishedAsync(notification, CancellationToken.None);

        wall.Verify(client => client.OverlayRevisionPublished(
            It.Is<OverlayRevisionPublishedHubMessage>(message => message.Publication == 2)));
    }

    [Fact]
    public async Task The_archived_frame_names_the_publication_that_ended()
    {
        OverlayLifecycleArchivedNotification notification = new(
            [Munich], Guid.CreateVersion7(), 1, DateTimeOffset.UnixEpoch, Publication: 1);

        await Broadcaster().OverlayArchivedAsync(notification, CancellationToken.None);

        wall.Verify(client => client.OverlayRevisionArchived(
            It.Is<OverlayRevisionArchivedHubMessage>(message => message.Publication == 1)));
    }

    private SignalRLayoutLifecycleBroadcaster Broadcaster()
    {
        Mock<IHubContext<LayoutLifecycleHub, ILayoutLifecycleClient>> hub = new();
        hub.Setup(context => context.Clients.Group(LayoutLifecycleHub.FabGroup("munich"))).Returns(wall.Object);

        return new SignalRLayoutLifecycleBroadcaster(
            hub.Object, NullLogger<SignalRLayoutLifecycleBroadcaster>.Instance);
    }
}
