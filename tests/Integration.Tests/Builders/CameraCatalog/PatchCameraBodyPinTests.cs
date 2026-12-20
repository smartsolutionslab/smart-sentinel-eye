using System.Text.Json;

namespace SmartSentinelEye.Integration.Tests.Builders.CameraCatalog;

[Trait("Category", "FixtureLogic")]
public sealed class PatchCameraBodyPinTests
{
    [Fact]
    public void The_rename_patch_body_as_written_today_serialises_to_name_only()
    {
        var renamed = "Line-1-Renamed";

        // Row A: tests/Integration.Tests/CameraCatalog/CameraFabResolutionIntegrationTests.cs:134 at the base.
        var rowA = new { name = renamed };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe("""{"name":"Line-1-Renamed"}""");
    }

    [Fact]
    public void The_change_address_patch_body_as_written_today_serialises_to_rtsp_url_only()
    {
        var corrected = "rtsp://10.0.5.45/h264";

        // Row A: tests/Integration.Tests/CameraCatalog/CameraFabResolutionIntegrationTests.cs:136 at the base.
        var rowA = new { rtspUrl = corrected };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe("""{"rtspUrl":"rtsp://10.0.5.45/h264"}""");
    }
}
