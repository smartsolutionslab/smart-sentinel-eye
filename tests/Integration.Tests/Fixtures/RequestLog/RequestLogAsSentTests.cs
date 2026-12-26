using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SmartSentinelEye.Integration.Tests.Fixtures.RequestLog;

[Trait("Category", "FixtureLogic")]
public class RequestLogAsSentTests
{
    private static readonly JsonSerializerOptions IgnoringNulls = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static readonly JsonSerializerOptions PascalCase = new() { PropertyNamingPolicy = null };

    [Fact]
    public async Task A_JsonContent_that_ignores_nulls_is_logged_without_the_null_member()
    {
        using RequestLogRig rig = new();

        var server = await SendAsync(rig, JsonContent.Create(new { name = "wall", grid = (string?)null }, options: IgnoringNulls));

        server.SeenBody.ShouldBe("""{"name":"wall"}""");
        RequestLogRig.Only(rig.RequestLines())["body"]!.ToJsonString().ShouldBe("""{"name":"wall"}""");
        server.SeenContentLength.ShouldBeNull("recording must not buffer the content.");
    }

    [Fact]
    public async Task A_JsonContent_with_its_own_naming_policy_is_logged_with_the_member_names_it_sent()
    {
        using RequestLogRig rig = new();

        var server = await SendAsync(rig, JsonContent.Create(new { Name = "wall" }, options: PascalCase));

        server.SeenBody.ShouldBe("""{"Name":"wall"}""");
        RequestLogRig.Only(rig.RequestLines())["body"]!.ToJsonString().ShouldBe("""{"Name":"wall"}""");
    }

    [Fact]
    public async Task A_header_added_without_validation_reaches_the_inner_handler_unchanged()
    {
        using RequestLogRig rig = new();
        var (invoker, server) = rig.Bare();

        rig.Begin();
        using HttpRequestMessage message = new(HttpMethod.Get, "https://x.test/cameras");
        message.Headers.TryAddWithoutValidation("Cache-Control", "no-cache,no-store");
        message.Headers.TryAddWithoutValidation("If-Match", " \"3\" ");
        using var response = await invoker.SendAsync(message, CancellationToken.None);
        RequestLogRig.End();

        server.SeenHeaders["cache-control"].ShouldBe("no-cache,no-store");
        server.SeenHeaders["if-match"].ShouldBe(" \"3\" ");
    }

    [Fact]
    public async Task A_header_added_without_validation_is_logged_as_sent()
    {
        using RequestLogRig rig = new();

        var lines = await rig.RecordAsync(async client =>
        {
            using HttpRequestMessage message = new(HttpMethod.Get, "https://x.test/cameras");
            message.Headers.TryAddWithoutValidation("Cache-Control", "no-cache,no-store");
            message.Headers.TryAddWithoutValidation("If-Match", " \"3\" ");
            using var response = await client.SendAsync(message);
        });

        var headers = RequestLogRig.Only(lines)["headers"]!;
        headers["cache-control"]!.GetValue<string>().ShouldBe("no-cache,no-store");
        headers["if-match"]!.GetValue<string>().ShouldBe(" \"3\" ");
    }

    private static async Task<RequestLogRig.CountingServer> SendAsync(
        RequestLogRig rig,
        JsonContent content)
    {
        var (invoker, server) = rig.Bare();

        rig.Begin();
        using (content)
        {
            using HttpRequestMessage message = new(HttpMethod.Post, "https://x.test/layouts") { Content = content };
            using var response = await invoker.SendAsync(message, CancellationToken.None);
        }

        RequestLogRig.End();

        return server;
    }
}
