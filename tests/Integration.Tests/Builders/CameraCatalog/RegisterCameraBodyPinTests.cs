using System.Text.Json;
using SmartSentinelEye.Integration.Tests.Builders.WireEquivalence;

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

    [Fact]
    public void The_register_camera_builder_defaults_are_wire_equivalent_to_the_body_as_written_today()
    {
        var rowA = new { name = "Line-1-Entrance", rtspUrl = "rtsp://10.0.5.12/h264" };

        var rowB = new RegisterCameraBodyBuilder().Build();

        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read("CameraCatalog/RegisterCameraBody.wire.json"));
    }

    [Fact]
    public void The_register_camera_builder_setters_are_wire_equivalent_to_the_body_as_written_today()
    {
        var name = "edit-fixed";

        // Row A: tests/Integration.Tests/CameraCatalog/ChangeCameraAddressIntegrationTests.cs:217 at the base,
        // with OriginalUrl (:47) = "rtsp://10.0.7.12/h264".
        var rowA = new { name, rtspUrl = "rtsp://10.0.7.12/h264" };

        var rowB = new RegisterCameraBodyBuilder().WithName(name).WithRtspUrl("rtsp://10.0.7.12/h264").Build();

        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read("CameraCatalog/RegisterCameraBody.wire.json"));
    }
}
