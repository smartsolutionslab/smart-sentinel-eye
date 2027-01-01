namespace SmartSentinelEye.Integration.Tests.ApiGateway;

/// <summary>Which browser origins the gateway answers, with its shipped settings and with a deployment's own.</summary>
[Trait("Category", "FixtureLogic")]
public class GatewayCorsTests
{
    [Theory]
    [InlineData("http://localhost:5173")]
    [InlineData("http://localhost:5174")]
    [InlineData("http://localhost:5175")]
    [InlineData("https://localhost:5173")]
    [InlineData("https://localhost:5174")]
    [InlineData("https://localhost:5175")]
    public async Task The_shipped_settings_allow_no_local_origin(string origin)
    {
        await using var gateway = await GatewayTestHost.StartAsync();

        var response = await PreflightAsync(gateway, origin);

        response.Headers.Contains("Access-Control-Allow-Origin").ShouldBeFalse();
        response.Headers.Contains("Access-Control-Allow-Credentials").ShouldBeFalse();
    }

    [Fact]
    public async Task Only_the_origin_a_deployment_lists_is_allowed()
    {
        const string listed = "https://kiosk.fab.example";
        await using var gateway = await GatewayTestHost.StartAsync(overrides => overrides["Cors:AllowedOrigins:0"] = listed);

        var allowed = await PreflightAsync(gateway, listed);
        var refused = await PreflightAsync(gateway, "https://other.fab.example");

        allowed.Headers.GetValues("Access-Control-Allow-Origin").ShouldBe([listed]);
        refused.Headers.Contains("Access-Control-Allow-Origin").ShouldBeFalse();
    }

    private static async Task<HttpResponseMessage> PreflightAsync(GatewayTestHost gateway, string origin)
    {
        using HttpRequestMessage preflight = new(HttpMethod.Options, "/camera-catalog/cameras");
        preflight.Headers.Add("Origin", origin);
        preflight.Headers.Add("Access-Control-Request-Method", "GET");

        return await gateway.Client.SendAsync(preflight);
    }
}
