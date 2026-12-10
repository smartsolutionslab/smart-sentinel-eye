using System.Globalization;
using SmartSentinelEye.CameraCatalog.Application.EventHandlers;
using SmartSentinelEye.CameraCatalog.Application.Tests.Fakes;
using SmartSentinelEye.CameraCatalog.Domain.Camera;
using SmartSentinelEye.CameraCatalog.Domain.Camera.Events;
using SmartSentinelEye.Shared.Contracts.CameraCatalog;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.CameraCatalog.Application.Tests.EventHandlers;

public class CameraRenamedDomainEventHandlerTests
{
    private static readonly DateTimeOffset Moment =
        DateTimeOffset.Parse("2026-10-14T09:00:00Z", CultureInfo.InvariantCulture);

    [Fact]
    public async Task A_rename_publishes_one_integration_event_mapped_from_the_domain_event()
    {
        FakeEventBus bus = new();
        CameraRenamedDomainEventHandler handler = new(bus);
        var domainEvent = Renamed();

        await handler.Handle(domainEvent, CancellationToken.None);

        var published = bus.Published.OfType<CameraRenamedV1>().ShouldHaveSingleItem();
        published.Camera.ShouldBe(domainEvent.Camera.Value);
        published.Fab.ShouldBe("munich");
        published.PreviousName.ShouldBe("line-4-intake");
        published.Name.ShouldBe("line-4-inlet");
        published.RenamedAt.ShouldBe(Moment);
        published.RenamedBy.ShouldBe(domainEvent.RenamedBy.Value);
    }

    [Fact]
    public async Task The_published_event_metadata_carries_the_fab_the_moment_and_the_operator_as_actor()
    {
        FakeEventBus bus = new();
        CameraRenamedDomainEventHandler handler = new(bus);
        var domainEvent = Renamed();

        await handler.Handle(domainEvent, CancellationToken.None);

        var metadata = bus.Published.OfType<CameraRenamedV1>().ShouldHaveSingleItem().Metadata;
        metadata.Fab.ShouldBe("munich");
        metadata.OccurredAt.ShouldBe(Moment);
        metadata.Actor.ShouldBe(domainEvent.RenamedBy.Value);
        metadata.EventIdentifier.ShouldNotBe(Guid.Empty);
    }

    private static CameraRenamedDomainEvent Renamed() =>
        new(
            Camera: CameraIdentifier.New(),
            Fab: FabIdentifier.From("munich"),
            PreviousName: CameraName.From("line-4-intake"),
            Name: CameraName.From("line-4-inlet"),
            RenamedAt: Moment,
            RenamedBy: OperatorIdentifier.From(Guid.CreateVersion7()));
}
