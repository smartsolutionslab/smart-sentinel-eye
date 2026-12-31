using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using SmartSentinelEye.LayoutComposition.Application.EventHandlers;
using SmartSentinelEye.LayoutComposition.Application.Queries.Handlers;
using SmartSentinelEye.LayoutComposition.Application.Tests.Fakes;
using SmartSentinelEye.LayoutComposition.Domain.Tests.Layout.Builders;
using SmartSentinelEye.Shared.Contracts;
using SmartSentinelEye.Shared.Contracts.OverlayDesigner;

namespace SmartSentinelEye.LayoutComposition.Application.Tests.EventHandlers;

public class OverlayRevisionArchivedV1HandlerTests
{
    private static readonly DateTimeOffset Moment =
        DateTimeOffset.Parse("2026-05-28T08:14:33.040Z", CultureInfo.InvariantCulture);
    private static readonly EventMetadata TestMetadata = new(
        Guid.Parse("00000000-0000-0000-0000-0000000000aa"),
        DateTimeOffset.Parse("2026-05-29T08:00:00Z", CultureInfo.InvariantCulture),
        null,
        null);

    [Fact]
    public async Task Relays_the_overlay_archive_onto_the_broadcaster()
    {
        var overlay = Guid.CreateVersion7();
        var builder = new LayoutBuilder()
            .WithFab(FabIdentifier.From("dresden"))
            .WithOverlay(OverlayIdentifier.From(overlay))
            .At(Moment);
        var layout = builder.Build();
        layout.Publish(LayoutRevisionNumber.One, builder.Operator, builder.Clock);
        InMemoryLayoutRepository layouts = new();
        layouts.Add(layout);

        FakeLayoutLifecycleBroadcaster broadcaster = new();
        OverlayRevisionArchivedV1Handler handler = new(
            broadcaster,
            new FabsReferencingOverlayQueryHandler(new InMemoryLayoutQuerySource(layouts)),
            NullLogger<OverlayRevisionArchivedV1Handler>.Instance);

        OverlayRevisionArchivedV1 message = new(
            Overlay: overlay,
            RevisionNumber: 2,
            ArchivedAt: Moment,
            ArchivedBy: Guid.CreateVersion7(),
            Metadata: TestMetadata,
            Publication: 4);

        await handler.Handle(message, CancellationToken.None);

        var notification = broadcaster.OverlaysArchived.ShouldHaveSingleItem();
        notification.Overlay.ShouldBe(overlay);
        notification.RevisionNumber.ShouldBe(2);
        notification.ArchivedAt.ShouldBe(Moment);
        notification.Publication.ShouldBe(4);
        notification.Fabs.Select(fab => fab.Value).ShouldBe(["dresden"]);
    }
}
