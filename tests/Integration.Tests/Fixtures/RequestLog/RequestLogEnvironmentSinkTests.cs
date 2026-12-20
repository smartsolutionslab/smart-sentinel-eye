using System.IO;
using System.Text.Json.Nodes;

namespace SmartSentinelEye.Integration.Tests.Fixtures.RequestLog;

[Trait("Category", "FixtureLogic")]
[Collection(RequestLogVariableIsolation.Name)]
public sealed class RequestLogEnvironmentSinkTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), $"request-log-environment-{Guid.NewGuid():N}");

    [Fact]
    public async Task A_real_tests_request_lines_and_end_line_go_to_the_environment_sink_when_its_requests_went_through_a_rig_client()
    {
        var environmentLog = Path.Combine(directory, "environment.jsonl");
        var method = typeof(RequestLogEnvironmentSinkTests).GetMethod(nameof(A_real_tests_request_lines_and_end_line_go_to_the_environment_sink_when_its_requests_went_through_a_rig_client))!;
        RecordRequestsPerTestAttribute attribute = new();
        using RequestLogRig rig = new();

        await WithEnvironmentAsync(environmentLog, async () =>
        {
            attribute.Before(method);
            try
            {
                using var response = await rig.Client.GetAsync("https://x.test/cameras");
            }
            finally
            {
                attribute.After(method);
            }
        });

        List<JsonObject> written = [];
        if (File.Exists(environmentLog))
        {
            written = [.. (await File.ReadAllLinesAsync(environmentLog)).Select(line => JsonNode.Parse(line)!.AsObject())];
        }

        written.Count(line => line.ContainsKey("method")).ShouldBe(1, "the request line goes to the shard's log.");
        written.Count(line => line.ContainsKey("end")).ShouldBe(1, "so does the end line, or the comparison reads the test as unlogged.");
        rig.RawLog().ShouldBeEmpty("the rig's own sink gets nothing of a real test's requests.");
    }

    // Guard, green today: a real test sees its own scope.
    [Fact]
    public void The_request_log_scope_of_a_running_test_names_that_test()
    {
        var scope = RequestLogScope.Current;

        scope.ShouldNotBeNull();
        scope.IsTest.ShouldBeTrue();
        scope.Test.ShouldBe($"{typeof(RequestLogEnvironmentSinkTests).FullName}.{nameof(The_request_log_scope_of_a_running_test_names_that_test)}");
    }

    public void Dispose()
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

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
