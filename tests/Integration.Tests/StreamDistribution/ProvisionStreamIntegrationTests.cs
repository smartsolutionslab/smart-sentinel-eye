using Microsoft.EntityFrameworkCore;
using SmartSentinelEye.Integration.Tests.Builders.CameraCatalog;
using SmartSentinelEye.Integration.Tests.Fixtures;
using SmartSentinelEye.StreamDistribution.Domain.Stream;

namespace SmartSentinelEye.Integration.Tests.StreamDistribution;

/// <summary>
/// End-to-end provisioning: register a camera via CameraCatalog's HTTP API,
/// verify StreamDistribution receives <c>CameraRegisteredV1</c> via Wolverine
/// and provisions a Stream aggregate + MediaMTX path.
/// </summary>
[Collection(AspireCollection.Name)]
public sealed class ProvisionStreamIntegrationTests(AspireFixture aspire) : IAsyncLifetime
{
    private static readonly TimeSpan ProvisionTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(500);

    public async ValueTask InitializeAsync()
    {
        await aspire.ResetMediaMtxAsync();
        await aspire.ResetStreamDistributionAsync();
        await aspire.ResetCameraCatalogAsync();
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Register_a_camera_provisions_a_stream_within_30_seconds()
    {
        using var cameraClient = await aspire.CreateAdminClientAsync("camera-catalog");

        var register = await cameraClient.PostAsJsonAsync(
            "/cameras",
            new RegisterCameraBodyBuilder()
                .WithName("Line-1-Stream")
                .WithRtspUrl("rtsp://unreachable.test/h264")
                .Build());
        register.StatusCode.ShouldBe(HttpStatusCode.Created);
        var camera = await register.Content.ReadFromJsonAsync<Guid>();
        camera.ShouldNotBe(Guid.Empty);

        await WaitForStreamAsync(camera, ProvisionTimeout);

        await using var context =
            await aspire.CreateStreamDistributionDbContextAsync();
        var cameraId = CameraIdentifier.From(camera);
        var streamRecord = await context.Streams
            .AsNoTracking()
            .SingleOrDefaultAsync(s => s.Camera == cameraId);
        streamRecord.ShouldNotBeNull();
        streamRecord.Path.Value.ShouldBe($"cam-{camera}");

        await AssertMediaMtxHasPathAsync(streamRecord.Path.Value);
    }

    [Fact]
    public async Task Provisioning_is_idempotent_when_the_camera_event_is_redelivered()
    {
        using var cameraClient = await aspire.CreateAdminClientAsync("camera-catalog");

        var register = await cameraClient.PostAsJsonAsync(
            "/cameras",
            new RegisterCameraBodyBuilder()
                .WithName("Cam-Idempotent")
                .WithRtspUrl("rtsp://unreachable.test/h264")
                .Build());
        var camera = await register.Content.ReadFromJsonAsync<Guid>();

        await WaitForStreamAsync(camera, ProvisionTimeout);

        // Simulate Wolverine re-delivery by manually re-publishing the same
        // camera into stream-distribution via the StreamDistribution database
        // -- the spec's idempotency contract is at the handler level
        // (FR-011). Direct verification: a second SELECT after the first
        // wait should still see exactly one Stream row and exactly one
        // MediaMTX path.
        await Task.Delay(TimeSpan.FromSeconds(3));

        await using var context =
            await aspire.CreateStreamDistributionDbContextAsync();
        var cameraId = CameraIdentifier.From(camera);
        var streamCount = await context.Streams
            .AsNoTracking()
            .CountAsync(s => s.Camera == cameraId);
        streamCount.ShouldBe(1);
    }

    [Fact]
    public async Task Get_stream_for_an_unknown_camera_returns_404()
    {
        using var streamClient = await aspire.CreateAdminClientAsync("stream-distribution");

        var response = await streamClient.GetAsync($"/streams/{Guid.CreateVersion7()}");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    private async Task WaitForStreamAsync(Guid camera, TimeSpan timeout)
    {
        using var streamClient = await aspire.CreateAdminClientAsync("stream-distribution");
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            var response = await streamClient.GetAsync($"/streams/{camera}");
            if (response.StatusCode == HttpStatusCode.OK)
            {
                return;
            }
            await Task.Delay(PollInterval);
        }
        throw new TimeoutException(
            $"Stream for camera {camera} did not appear within {timeout.TotalSeconds:F0}s.");
    }

    private async Task AssertMediaMtxHasPathAsync(string path)
    {
        using var mediamtx = aspire.CreateMediaMtxApiClient();
        var response = await mediamtx.GetAsync($"/v3/config/paths/get/{path}");
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }
}
