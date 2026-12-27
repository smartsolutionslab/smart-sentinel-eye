using System.Globalization;
using SmartSentinelEye.CameraCatalog.Application.EventHandlers;
using SmartSentinelEye.CameraCatalog.Application.Tests.Fakes;
using SmartSentinelEye.CameraCatalog.Domain.Camera;
using SmartSentinelEye.CameraCatalog.Domain.Camera.Events;
using SmartSentinelEye.Shared.Contracts.CameraCatalog;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.CameraCatalog.Application.Tests.EventHandlers;

public class CameraRetiredDomainEventHandlerTests
{
    private static readonly DateTimeOffset Moment =
        DateTimeOffset.Parse("2026-12-27T09:00:00Z", CultureInfo.InvariantCulture);

    [Fact]
    public async Task The_published_retirement_carries_the_cameras_address()
    {
        FakeEventBus bus = new();
        CameraRetiredDomainEvent domainEvent = new(
            Camera: CameraIdentifier.New(),
            Fab: FabIdentifier.From("munich"),
            Name: CameraName.From("line-3-inlet"),
            RetiredAt: Moment,
            RetiredBy: OperatorIdentifier.From(Guid.CreateVersion7()),
            Url: RtspUrl.From("rtsp://10.0.5.12/h264"));

        await new CameraRetiredDomainEventHandler(bus).Handle(domainEvent, CancellationToken.None);

        var published = bus.Published.OfType<CameraRetiredV1>().ShouldHaveSingleItem();
        published.Camera.ShouldBe(domainEvent.Camera.Value);
        published.Url.ShouldBe("rtsp://10.0.5.12/h264");
    }
}
