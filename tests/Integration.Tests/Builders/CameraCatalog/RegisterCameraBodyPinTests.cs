using System.Text.Json;

namespace SmartSentinelEye.Integration.Tests.Builders.CameraCatalog;

[Trait("Category", "FixtureLogic")]
public sealed class RegisterCameraBodyPinTests
{
    [Fact]
    public void The_register_camera_body_as_written_today_serialises_to_name_and_rtsp_url()
    {
        // Row A: tests/Integration.Tests/CameraCatalog/RegisterCameraIntegrationTests.cs:21 at the base.
        var rowA = new { name = "Line-1-Entrance", rtspUrl = "rtsp://10.0.5.12/h264" };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe("""{"name":"Line-1-Entrance","rtspUrl":"rtsp://10.0.5.12/h264"}""");
    }
}
