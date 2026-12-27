namespace SmartSentinelEye.Architecture.Tests;

public class CameraNameFilterNullCharacterEndpointTests
{
    [Fact]
    public async Task A_name_filter_carrying_the_null_character_is_answered_400()
    {
        await using var host = new CameraCatalogEndpointHost();

        var response = await host.SendAsync(
            "GET",
            "/cameras/",
            CameraCatalogEndpointHost.Operator(Guid.CreateVersion7(), "munich"),
            new InProcessRequest(Query: "?name=a%00b"));

        response.Status.ShouldBe(400);
        response.Body.ShouldContain("CAMERA_INVALID_REQUEST");
        host.QuerySource.VerifyNoOtherCalls();
    }
}
