using Moq;
using SmartSentinelEye.CameraCatalog.Domain.Camera;
using SmartSentinelEye.CameraCatalog.Domain.Camera.Events;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Architecture.Tests;

/// <summary>
/// <c>PATCH /cameras/{camera}</c> carrying a name and an address is one edit under one <c>If-Match</c>:
/// both are applied by one save, or neither is (ADR-0178).
/// </summary>
public class CameraCombinedPatchEndpointTests
{
    private const string Patch = "/cameras/{camera:guid}";
    private const string OriginalName = "Dock 1";
    private const string OriginalUrl = "rtsp://10.0.0.5/stream";
    private const string Both = """{"rtspUrl":"rtsp://10.0.0.9/stream","name":"Dock 2"}""";

    private static readonly Guid Subject = new("0190a0f0-0000-7000-8000-000000000001");

    [Fact]
    public async Task Both_attributes_are_stored_by_one_save_that_announces_both()
    {
        await using var host = new CameraCatalogEndpointHost();
        var camera = Existing(host);

        var response = await Send(host, camera.Id.Value, Both, ifMatch: "0");

        response.Status.ShouldBe(204);
        camera.Name.Value.ShouldBe("Dock 2");
        camera.Url.Value.ShouldBe("rtsp://10.0.0.9/stream");
        camera.PendingEvents.OfType<CameraRenamedDomainEvent>().Count().ShouldBe(1);
        camera.PendingEvents.OfType<CameraAddressChangedDomainEvent>().Count().ShouldBe(1);
        host.Cameras.Verify(cameras => cameras.SaveAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData("""{"rtspUrl":"http://camera","name":"Dock 2"}""", "value must start with 'rtsp://'.")]
    [InlineData("""{"rtspUrl":"rtsp://user:secret@10.0.0.9/stream","name":"Dock 2"}""", "value")]
    public async Task An_invalid_address_leaves_the_valid_name_unapplied(string body, string expected)
    {
        await using var host = new CameraCatalogEndpointHost();
        var camera = Existing(host);

        var response = await Send(host, camera.Id.Value, body, ifMatch: "0");

        response.Status.ShouldBe(400);
        response.Body.ShouldContain(expected);
        response.Body.ShouldNotContain("not both");
        response.Body.ShouldNotContain("secret");
        ShouldBeUntouched(host, camera);
    }

    [Fact]
    public async Task An_invalid_name_leaves_the_valid_address_unapplied()
    {
        await using var host = new CameraCatalogEndpointHost();
        var camera = Existing(host);
        var body = $$"""{"rtspUrl":"rtsp://10.0.0.9/stream","name":"{{new string('x', 201)}}"}""";

        var response = await Send(host, camera.Id.Value, body, ifMatch: "0");

        response.Status.ShouldBe(400);
        response.Body.ShouldContain("no more than 200");
        ShouldBeUntouched(host, camera);
    }

    [Fact]
    public async Task A_taken_name_leaves_the_address_unapplied()
    {
        await using var host = new CameraCatalogEndpointHost();
        var camera = Existing(host);
        host.Cameras
            .Setup(cameras => cameras.ExistsByNameAsync(
                It.IsAny<FabIdentifier>(),
                It.IsAny<CameraName>(),
                It.IsAny<Option<CameraIdentifier>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var response = await Send(host, camera.Id.Value, Both, ifMatch: "0");

        response.Status.ShouldBe(409);
        response.Body.ShouldContain("CAMERA_NAME_TAKEN");
        ShouldBeUntouched(host, camera);
    }

    [Fact]
    public async Task A_stale_version_applies_neither()
    {
        await using var host = new CameraCatalogEndpointHost();
        var camera = Existing(host);

        var response = await Send(host, camera.Id.Value, Both, ifMatch: "5");

        response.Status.ShouldBe(412);
        response.Body.ShouldContain("CAMERA_VERSION_STALE");
        ShouldBeUntouched(host, camera);
    }

    [Fact]
    public async Task A_retired_camera_takes_neither()
    {
        await using var host = new CameraCatalogEndpointHost();
        var camera = Existing(host);
        camera.Retire(OperatorIdentifier.From(Subject), host.Clock.Object);

        var response = await Send(host, camera.Id.Value, Both, ifMatch: "0");

        response.Status.ShouldBe(409);
        response.Body.ShouldContain("CAMERA_RETIRED");
        ShouldBeUntouched(host, camera);
    }

    private static void ShouldBeUntouched(CameraCatalogEndpointHost host, Camera camera)
    {
        camera.Name.Value.ShouldBe(OriginalName);
        camera.Url.Value.ShouldBe(OriginalUrl);
        host.Cameras.Verify(cameras => cameras.SaveAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    private static Camera Existing(CameraCatalogEndpointHost host)
    {
        var camera = Camera.Register(
            FabIdentifier.From("dresden"),
            CameraName.From(OriginalName),
            RtspUrl.From(OriginalUrl),
            OperatorIdentifier.From(Subject),
            host.Clock.Object);
        camera.ClearPendingEvents();
        host.Cameras
            .Setup(cameras => cameras.GetWithinFabAsync(
                FabIdentifier.From("dresden"), camera.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Option<Camera>.Some(camera));

        return camera;
    }

    private static Task<InProcessResponse> Send(
        CameraCatalogEndpointHost host, Guid identifier, string body, string ifMatch) =>
        host.SendAsync(
            "PATCH",
            Patch,
            CameraCatalogEndpointHost.Operator(Subject, "dresden"),
            new InProcessRequest(
                Route: new Dictionary<string, string> { ["camera"] = identifier.ToString() },
                BodyJson: body,
                Headers: new Dictionary<string, string> { ["If-Match"] = $"\"{ifMatch}\"" }));
}
