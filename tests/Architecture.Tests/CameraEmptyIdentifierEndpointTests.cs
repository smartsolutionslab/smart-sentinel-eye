namespace SmartSentinelEye.Architecture.Tests;

public class CameraEmptyIdentifierEndpointTests
{
    [Theory]
    [InlineData("GET", "/cameras/{camera:guid}")]
    [InlineData("GET", "/cameras/{camera:guid}/address")]
    [InlineData("POST", "/cameras/{camera:guid}/retire")]
    public async Task An_all_zero_camera_identifier_is_answered_400(string method, string pattern)
    {
        await using var host = new CameraCatalogEndpointHost();

        var response = await host.SendAsync(
            method,
            pattern,
            CameraCatalogEndpointHost.Operator(Guid.CreateVersion7(), "munich"),
            new InProcessRequest(Route: new Dictionary<string, string> { ["camera"] = Guid.Empty.ToString() }));

        response.Status.ShouldBe(400);
        response.Body.ShouldContain("CAMERA_INVALID_REQUEST");
        host.Cameras.VerifyNoOtherCalls();
        host.QuerySource.VerifyNoOtherCalls();
    }
}
