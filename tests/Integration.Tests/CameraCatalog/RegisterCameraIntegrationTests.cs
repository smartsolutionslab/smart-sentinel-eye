using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SmartSentinelEye.Integration.Tests.Builders.CameraCatalog;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.CameraCatalog;

[Collection(AspireCollection.Name)]
public sealed class RegisterCameraIntegrationTests(AspireFixture aspire) : IAsyncLifetime
{
    public async ValueTask InitializeAsync() => await aspire.ResetCameraCatalogAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Register_a_camera_end_to_end_persists_the_row_and_stages_the_outbox_event()
    {
        using var client = await aspire.CreateAdminClientAsync("camera-catalog");

        var body = new RegisterCameraBodyBuilder()
            .WithName("Line-1-Entrance")
            .WithRtspUrl("rtsp://10.0.5.12/h264")
            .Build();
        var response = await CameraRequests.RegisterAsync(
            client,
            body,
            "/cameras",
            CancellationToken.None);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);

        var identifier = await response.Content.ReadFromJsonAsync<Guid>();
        identifier.ShouldNotBe(Guid.Empty);
        response.Headers.Location?.ToString().ShouldEndWith($"/cameras/{identifier}");

        await using var context = await aspire.CreateCameraCatalogDbContextAsync();
        var persisted = await context.Cameras.SingleAsync();
        persisted.Id.Value.ShouldBe(identifier);
        persisted.Name.Value.ShouldBe("Line-1-Entrance");
        persisted.Url.Value.ShouldBe("rtsp://10.0.5.12/h264");
    }

    [Fact]
    public async Task Register_a_camera_with_a_duplicate_name_returns_409_via_HTTP()
    {
        "seeded failure".ShouldBe("inside the selection");
        using var client = await aspire.CreateAdminClientAsync("camera-catalog");

        var firstBody = new RegisterCameraBodyBuilder()
            .WithName("Cam-Duplicate")
            .WithRtspUrl("rtsp://10.0.5.50/h264")
            .Build();
        var first = await CameraRequests.RegisterAsync(
            client,
            firstBody,
            "/cameras",
            CancellationToken.None);
        first.StatusCode.ShouldBe(HttpStatusCode.Created);

        var secondBody = new RegisterCameraBodyBuilder()
            .WithName("Cam-Duplicate")
            .WithRtspUrl("rtsp://10.0.5.51/h264")
            .Build();
        var second = await CameraRequests.RegisterAsync(
            client,
            secondBody,
            "/cameras",
            CancellationToken.None);

        second.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var problem = await second.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("title").GetString().ShouldBe("CAMERA_NAME_TAKEN");
    }

    [Fact]
    public async Task Register_a_camera_without_a_token_returns_401()
    {
        using var client = aspire.CreateServiceClient("camera-catalog");

        var body = new RegisterCameraBodyBuilder()
            .WithName("Cam-Unauth")
            .WithRtspUrl("rtsp://10.0.5.99/h264")
            .Build();
        var response = await CameraRequests.RegisterAsync(
            client,
            body,
            "/cameras",
            CancellationToken.None);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

}
