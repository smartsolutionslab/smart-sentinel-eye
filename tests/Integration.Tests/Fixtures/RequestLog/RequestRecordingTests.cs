using System.Net.Http.Json;

namespace SmartSentinelEye.Integration.Tests.Fixtures.RequestLog;

[Trait("Category", "FixtureLogic")]
public class RequestRecordingTests
{
    [Fact]
    public async Task A_request_sent_inside_the_scope_is_recorded_under_the_test_that_sent_it()
    {
        using RequestLogRig rig = new();

        var lines = await rig.RecordAsync(client => client.GetAsync("https://x.test/cameras?page=2"));

        lines.Count.ShouldBe(1);
        lines[0]["test"]!.GetValue<string>().ShouldContain(nameof(RequestLogRig.ScopedMethod));
        lines[0]["method"]!.GetValue<string>().ShouldBe("GET");
        lines[0]["path"]!.GetValue<string>().ShouldBe("/cameras");
        lines[0]["query"]!.GetValue<string>().ShouldContain("page=2");
        lines[0]["seq"]!.GetValue<int>().ShouldBe(1);
        lines[0]["target"]!.GetValue<string>().ShouldBe("x.test", "an authority no resource owns is written as its host, never its port.");
    }

    [Fact]
    public async Task Requests_in_one_scope_are_numbered_in_the_order_they_were_sent()
    {
        using RequestLogRig rig = new();

        var lines = await rig.RecordAsync(async client =>
        {
            await client.GetAsync("https://x.test/first");
            await client.GetAsync("https://x.test/second");
        });

        lines.Select(line => line["seq"]!.GetValue<int>()).ShouldBe([1, 2]);
        lines.Select(line => line["path"]!.GetValue<string>()).ShouldBe(["/first", "/second"]);
    }

    [Fact]
    public async Task Two_scopes_of_the_same_method_get_different_invocation_numbers()
    {
        using RequestLogRig rig = new();

        await rig.RecordAsync(client => client.GetAsync("https://x.test/row"));
        var lines = await rig.RecordAsync(client => client.GetAsync("https://x.test/row"));

        lines.Count.ShouldBe(2);
        lines[1]["invocation"]!.GetValue<int>().ShouldNotBe(lines[0]["invocation"]!.GetValue<int>());
        lines[1]["seq"]!.GetValue<int>().ShouldBe(1, "the sequence restarts with the scope.");
    }

    [Fact]
    public async Task A_request_from_a_task_started_before_the_test_is_not_attributed_to_it()
    {
        using RequestLogRig rig = new();
        TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var background = Task.Run(async () =>
        {
            await gate.Task;
            await rig.Client.GetAsync("https://x.test/background");
        });

        var lines = await rig.RecordAsync(async client =>
        {
            gate.SetResult();
            await background;
            await client.GetAsync("https://x.test/foreground");
        });

        lines.Select(line => line["path"]!.GetValue<string>()).ShouldBe(["/foreground"]);
    }

    [Fact]
    public async Task A_retried_GET_is_recorded_once()
    {
        using RequestLogRig rig = new(HttpStatusCode.ServiceUnavailable);

        var lines = await rig.RecordAsync(client => client.GetAsync("https://x.test/devices"));

        lines.Count.ShouldBe(1, "the recorder is outermost, so it sees one request however often the pipeline retries.");
        rig.Server.Attempts.ShouldBe(4, "the retry is still there underneath.");
    }

    [Fact]
    public async Task A_failing_POST_is_recorded_once_and_attempted_once()
    {
        using RequestLogRig rig = new(HttpStatusCode.ServiceUnavailable);

        var lines = await rig.RecordAsync(client => client.PostAsync("https://x.test/devices/register", new StringContent("{}")));

        lines.Count.ShouldBe(1);
        rig.Server.Attempts.ShouldBe(1);
    }

    [Fact]
    public async Task JsonContent_reaches_the_server_unbuffered_and_its_body_is_still_recorded()
    {
        using RequestLogRig rig = new();
        var (invoker, server) = rig.Bare();

        rig.Begin();
        using var content = JsonContent.Create(new { name = "wall" });
        using HttpRequestMessage message = new(HttpMethod.Post, "https://x.test/layouts") { Content = content };
        using var response = await invoker.SendAsync(message, CancellationToken.None);
        RequestLogRig.End();

        server.SeenContentType.ShouldBe(nameof(JsonContent));
        server.SeenContentLength.ShouldBeNull("a length known before the server asks means something buffered the content.");
        server.SeenBody.ShouldBe("""{"name":"wall"}""");
        RequestLogRig.Only(rig.RequestLines())["body"]!["name"]!.GetValue<string>().ShouldBe("wall");
    }

    [Fact]
    public async Task The_body_is_written_with_its_members_in_the_order_sent_and_its_numbers_as_sent()
    {
        using RequestLogRig rig = new();

        var lines = await rig.RecordAsync(client => RequestLogRig.PostJsonAsync(client, "/layouts", """{"b":1,"a":0.50}"""));

        RequestLogRig.Only(lines)["body"]!.ToJsonString().ShouldBe("""{"b":1,"a":0.50}""");
    }

    [Theory]
    [InlineData("""{"action":"\ud800"}""")]
    [InlineData("""["\ud800"]""")]
    public async Task A_JSON_body_whose_text_cannot_be_read_is_written_as_its_type_and_length(string json)
    {
        using RequestLogRig rig = new();

        var lines = await rig.RecordAsync(client => RequestLogRig.PostJsonAsync(client, "/streams", json));

        var body = RequestLogRig.Only(lines)["body"]!;
        body["length"]!.GetValue<long>().ShouldBe(json.Length);
        body["type"]!.GetValue<string>().ShouldBe(nameof(StringContent));
    }

    [Fact]
    public async Task Headers_are_lower_cased_and_the_transport_headers_are_left_out()
    {
        using RequestLogRig rig = new();

        var lines = await rig.RecordAsync(client => RequestLogRig.PostJsonAsync(
            client,
            "/layouts",
            "{}",
            headers =>
            {
                headers.TryAddWithoutValidation("If-Match", "\"3\"");
                headers.TryAddWithoutValidation("X-Fab", "fab-1");
                headers.TryAddWithoutValidation("User-Agent", "probe");
                headers.TryAddWithoutValidation("traceparent", "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01");
            }));

        var headers = RequestLogRig.Only(lines)["headers"]!.AsObject();
        headers["if-match"]!.GetValue<string>().ShouldBe("\"3\"");
        headers["x-fab"]!.GetValue<string>().ShouldBe("fab-1");
        headers.ContainsKey("user-agent").ShouldBeFalse();
        headers.ContainsKey("traceparent").ShouldBeFalse();
        RequestLogRig.Only(lines)["contentType"]!.GetValue<string>().ShouldBe("application/json", "the media type, without its charset.");
    }
}
