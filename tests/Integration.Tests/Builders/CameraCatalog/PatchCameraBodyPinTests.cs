using System.Text.Json;
using SmartSentinelEye.Integration.Tests.Builders.WireEquivalence;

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

    [Fact]
    public void The_rename_patch_builder_is_wire_equivalent_to_the_body_as_written_today()
    {
        var rowA = new { name = "Line-1-Renamed" };

        var rowB = new PatchCameraBodyBuilder().WithName("Line-1-Renamed").Build();

        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read("CameraCatalog/PatchCameraBody.wire.json"));
    }

    [Fact]
    public void The_change_address_patch_builder_is_wire_equivalent_to_the_body_as_written_today()
    {
        var rowA = new { rtspUrl = "rtsp://10.0.5.45/h264" };

        var rowB = new PatchCameraBodyBuilder().WithRtspUrl("rtsp://10.0.5.45/h264").Build();

        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read("CameraCatalog/PatchCameraBody.wire.json"));
    }
}
