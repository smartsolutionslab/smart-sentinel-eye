using System.IO;
using System.Text.Json.Nodes;

namespace SmartSentinelEye.Integration.Tests.Fixtures.RequestLog;

[Trait("Category", "FixtureLogic")]
[Collection(RequestLogVariableIsolation.Name)]
public sealed class RequestLogControlFindingsTests : IDisposable
{
    private const string Rig = "RequestLogRig.ScopedMethod";

    private readonly string directory = Path.Combine(Path.GetTempPath(), $"request-log-findings-{Guid.NewGuid():N}");

    [Fact]
    public async Task A_scope_driven_by_hand_with_its_own_sink_writes_nothing_to_the_environment_sink_when_it_sends_a_request()
    {
        var environmentLog = Path.Combine(directory, "environment.jsonl");

        await WithEnvironmentAsync(environmentLog, async () =>
        {
            using RequestLogRig rig = new();
            await rig.RecordAsync(client => RequestLogRig.PostJsonAsync(client, "/cameras", """{"name":"cam"}"""));
        });

        RigLines(environmentLog).ShouldBeEmpty("the rig's scope belongs to its own sink, not to the shard's log.");
    }

    [Fact]
    public async Task A_scope_driven_by_hand_with_its_own_sink_writes_no_end_line_to_the_environment_sink_when_it_sends_nothing()
    {
        var environmentLog = Path.Combine(directory, "environment.jsonl");

        await WithEnvironmentAsync(environmentLog, async () =>
        {
            using RequestLogRig rig = new();
            await rig.RecordAsync(_ => Task.CompletedTask);
        });

        RigLines(environmentLog).ShouldBeEmpty("an empty rig scope must not turn into an incomplete test in the comparison.");
    }

    [Fact]
    public async Task An_instant_in_a_query_value_is_written_with_the_instant_role_and_the_other_parameters_stay_exact()
    {
        using RequestLogRig rig = new();

        var lines = await rig.RecordAsync(client => Get(
            client,
            "/events?fabId=munich&since=2026-12-18T14%3A58%3A00.3296268%2B00%3A00&note=a%20b&pageSize=50"));

        RequestLogRig.Only(lines)["query"]!.GetValue<string>().ShouldBe("fabId=munich&since=<instant#1>&note=a%20b&pageSize=50");
    }

    [Fact]
    public async Task An_instant_in_a_query_value_is_numbered_with_the_same_instant_in_the_body()
    {
        using RequestLogRig rig = new();

        var lines = await rig.RecordAsync(async client =>
        {
            await RequestLogRig.PostJsonAsync(client, "/events", """{"at":"2026-12-18T14:58:00.3296268+00:00"}""");
            await Get(client, "/events?occurredAfter=2026-12-18T14%3A58%3A00.3296268%2B00%3A00");
            await Get(client, "/events?occurredAfter=2026-12-18T15%3A00%3A00%2B00%3A00");
        });

        lines[0]["body"]!["at"]!.GetValue<string>().ShouldBe("<instant#1>");
        lines[1]["query"]!.GetValue<string>().ShouldBe("occurredAfter=<instant#1>");
        lines[2]["query"]!.GetValue<string>().ShouldBe("occurredAfter=<instant#2>");
    }

    [Fact]
    public async Task Two_different_cursors_are_written_as_cursor_one_and_cursor_two()
    {
        using RequestLogRig rig = new();

        var lines = await rig.RecordAsync(async client =>
        {
            await Get(client, "/events?pageSize=50&cursor=MjAyNi0xMi0xOFQxNDo1ODowMA%3D%3D");
            await Get(client, "/events?pageSize=50&cursor=MjAyNi0xMi0xOFQxNTowMDowMA%3D%3D");
        });

        lines.Select(line => line["query"]!.GetValue<string>()).ShouldBe(["pageSize=50&cursor=<cursor#1>", "pageSize=50&cursor=<cursor#2>"]);
    }

    [Fact]
    public async Task A_repeated_cursor_keeps_its_number()
    {
        using RequestLogRig rig = new();

        var lines = await rig.RecordAsync(async client =>
        {
            await Get(client, "/events?cursor=AAAA%3D%3D");
            await Get(client, "/events?cursor=BBBB%3D%3D");
            await Get(client, "/events?cursor=AAAA%3D%3D");
        });

        lines.Select(line => line["query"]!.GetValue<string>())
            .ShouldBe(["cursor=<cursor#1>", "cursor=<cursor#2>", "cursor=<cursor#1>"]);
    }

    [Fact]
    public async Task Cursor_numbering_starts_again_in_the_next_test()
    {
        using RequestLogRig rig = new();

        await rig.RecordAsync(client => Get(client, "/events?cursor=AAAA%3D%3D"));
        var lines = await rig.RecordAsync(client => Get(client, "/events?cursor=BBBB%3D%3D"));

        lines.Select(line => line["query"]!.GetValue<string>()).ShouldBe(["cursor=<cursor#1>", "cursor=<cursor#1>"]);
    }

    public void Dispose()
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static async Task Get(
        HttpClient client,
        string pathAndQuery)
    {
        using var response = await client.GetAsync($"https://x.test{pathAndQuery}");
    }

    private static List<string> RigLines(string file) =>
        File.Exists(file)
            ? [.. File.ReadAllLines(file).Where(line => JsonNode.Parse(line)?["test"]?.GetValue<string>().Contains(Rig, StringComparison.Ordinal) == true)]
            : [];

    private static async Task WithEnvironmentAsync(
        string value,
        Func<Task> act)
    {
        var previous = Environment.GetEnvironmentVariable(RequestLogSink.EnvironmentVariable);
        Environment.SetEnvironmentVariable(RequestLogSink.EnvironmentVariable, value);
        try
        {
            await act();
        }
        finally
        {
            Environment.SetEnvironmentVariable(RequestLogSink.EnvironmentVariable, previous);
        }
    }
}
