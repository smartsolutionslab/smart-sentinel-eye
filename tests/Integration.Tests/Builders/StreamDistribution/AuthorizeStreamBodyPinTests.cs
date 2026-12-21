using System.Text.Json;
using SmartSentinelEye.Integration.Tests.Builders.WireEquivalence;

namespace SmartSentinelEye.Integration.Tests.Builders.StreamDistribution;

[Trait("Category", "FixtureLogic")]
public sealed class AuthorizeStreamBodyPinTests
{
    [Fact]
    public void The_authorize_body_with_a_null_token_as_written_today_serialises_to_token_path_and_action()
    {
        var path = "cam-0192f0e0-0000-7000-8000-000000000001";

        // Row A: tests/Integration.Tests/StreamDistribution/WhepAuthIntegrationTests.cs:37 at the base,
        // also StreamDistribution/WhepAuthorizeRateLimitTests.cs:660 (the throttle probe's NoTokenBody;
        // the request recorder cannot see that client) and ApiGateway/GatewayRoutingIntegrationTests.cs:65.
        var rowA = new { token = (string?)null, path, action = "read" };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe("""{"token":null,"path":"cam-0192f0e0-0000-7000-8000-000000000001","action":"read"}""");
    }

    [Fact]
    public void The_authorize_body_with_a_token_as_written_today_serialises_to_token_path_and_action()
    {
        var token = "eyJ.token.value";
        var path = "cam-0192f0e0-0000-7000-8000-000000000001";

        // Row A: tests/Integration.Tests/StreamDistribution/WhepAuthIntegrationTests.cs:64 at the base;
        // the same shape at :49, :74, :86, :104 (action "publish"), :182 and :205, and in
        // WhepHandshakeLatencyTests.cs:66 and :74 (the latter inside a measured Stopwatch window).
        var rowA = new { token, path, action = "read" };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe("""{"token":"eyJ.token.value","path":"cam-0192f0e0-0000-7000-8000-000000000001","action":"read"}""");
    }

    [Fact]
    public void The_authorize_api_body_with_a_null_password_as_written_today_serialises_to_path_action_and_password()
    {
        // Row A: tests/Integration.Tests/StreamDistribution/WhepAuthIntegrationTests.cs:120 at the base.
        var rowA = new { path = "", action = "api", password = (string?)null };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe("""{"path":"","action":"api","password":null}""");
    }

    [Fact]
    public void The_authorize_api_body_with_a_password_as_written_today_serialises_to_path_action_and_password()
    {
        var password = "control-api-secret";

        // Row A: tests/Integration.Tests/StreamDistribution/WhepAuthIntegrationTests.cs:134 at the base;
        // the same shape at :151 (password is a bearer token there).
        var rowA = new { path = "", action = "api", password };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe("""{"path":"","action":"api","password":"control-api-secret"}""");
    }

    [Fact]
    public void The_authorize_body_without_an_action_as_written_today_serialises_to_a_null_token_and_path()
    {
        var path = "cam-0192f0e0-0000-7000-8000-000000000001";

        // Row A: tests/Integration.Tests/StreamDistribution/WhepAuthorizeRateLimitTests.cs:669 at the base
        // (the throttle probe's NoActionBody; the request recorder cannot see that client).
        var rowA = new { token = (string?)null, path };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe("""{"token":null,"path":"cam-0192f0e0-0000-7000-8000-000000000001"}""");
    }

    [Fact]
    public void The_authorize_builder_with_no_token_is_wire_equivalent_to_the_body_as_written_today()
    {
        var path = "cam-0192f0e0-0000-7000-8000-000000000001";
        var rowA = new { token = (string?)null, path, action = "read" };

        var rowB = new AuthorizeStreamBodyBuilder().WithoutToken().WithPath(path).Build();

        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read("StreamDistribution/AuthorizeStreamBody.wire.json"));
        JsonSerializer.Serialize(rowB, JsonSerializerOptions.Web).ShouldBe(JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web));
    }

    [Fact]
    public void The_authorize_builder_with_a_token_is_wire_equivalent_to_the_body_as_written_today()
    {
        var token = "eyJ.token.value";
        var path = "cam-0192f0e0-0000-7000-8000-000000000001";
        var rowA = new { token, path, action = "read" };

        var rowB = new AuthorizeStreamBodyBuilder().WithToken(token).WithPath(path).Build();

        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read("StreamDistribution/AuthorizeStreamBody.wire.json"));
        JsonSerializer.Serialize(rowB, JsonSerializerOptions.Web).ShouldBe(JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web));
    }

    [Fact]
    public void The_authorize_builder_with_the_publish_action_is_wire_equivalent_to_the_body_as_written_today()
    {
        var token = "eyJ.token.value";
        var path = "cam-0192f0e0-0000-7000-8000-000000000001";
        var rowA = new { token, path, action = "publish" };

        var rowB = new AuthorizeStreamBodyBuilder().WithToken(token).WithPath(path).WithAction("publish").Build();

        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read("StreamDistribution/AuthorizeStreamBody.wire.json"));
        JsonSerializer.Serialize(rowB, JsonSerializerOptions.Web).ShouldBe(JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web));
    }

    [Fact]
    public void The_authorize_api_builder_with_no_password_is_wire_equivalent_to_the_body_as_written_today()
    {
        var rowA = new { path = "", action = "api", password = (string?)null };

        var rowB = new AuthorizeApiBodyBuilder().WithoutPassword().Build();

        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read("StreamDistribution/AuthorizeStreamBody.wire.json"));
        JsonSerializer.Serialize(rowB, JsonSerializerOptions.Web).ShouldBe(JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web));
    }

    [Fact]
    public void The_authorize_api_builder_with_a_password_is_wire_equivalent_to_the_body_as_written_today()
    {
        var password = "control-api-secret";
        var rowA = new { path = "", action = "api", password };

        var rowB = new AuthorizeApiBodyBuilder().WithPassword(password).Build();

        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read("StreamDistribution/AuthorizeStreamBody.wire.json"));
        JsonSerializer.Serialize(rowB, JsonSerializerOptions.Web).ShouldBe(JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web));
    }

    [Fact]
    public void The_authorize_builder_without_an_action_is_wire_equivalent_to_the_body_as_written_today()
    {
        var path = "cam-0192f0e0-0000-7000-8000-000000000001";
        var rowA = new { token = (string?)null, path };

        var rowB = new AuthorizeStreamBodyBuilder().WithoutToken().WithPath(path).WithoutAction().Build();

        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read("StreamDistribution/AuthorizeStreamBody.wire.json"));
        JsonSerializer.Serialize(rowB, JsonSerializerOptions.Web).ShouldBe(JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web));
    }
}
