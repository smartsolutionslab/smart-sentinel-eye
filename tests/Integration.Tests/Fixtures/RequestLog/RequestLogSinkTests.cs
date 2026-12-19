using System.IO;

namespace SmartSentinelEye.Integration.Tests.Fixtures.RequestLog;

[Trait("Category", "FixtureLogic")]
[Collection(RequestLogVariableIsolation.Name)]
public sealed class RequestLogSinkTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), $"request-log-sink-{Guid.NewGuid():N}");

    [Fact]
    public void Appending_creates_the_missing_directory_and_writes_one_line_per_entry()
    {
        RequestLogSink sink = new(Path.Combine(directory, "TestResults", "request-log", "shard-1.jsonl"));

        sink.Append(["""{"seq":1}""", """{"seq":2}"""]);

        File.Exists(sink.Path).ShouldBeTrue();
        File.ReadAllLines(sink.Path).ShouldBe(["""{"seq":1}""", """{"seq":2}"""]);
    }

    [Fact]
    public void A_second_append_adds_to_the_file_instead_of_replacing_it()
    {
        RequestLogSink sink = new(Path.Combine(directory, "shard-2.jsonl"));

        sink.Append(["first"]);
        sink.Append(["second"]);

        File.Exists(sink.Path).ShouldBeTrue();
        File.ReadAllLines(sink.Path).ShouldBe(["first", "second"]);
    }

    [Fact]
    public void The_environment_variable_names_the_file_the_sink_writes()
    {
        var path = Path.Combine(directory, "from-environment.jsonl");

        var sink = WithEnvironment(path, RequestLogSink.FromEnvironment);

        sink.ShouldNotBeNull();
        sink.Path.ShouldBe(path);
    }

    [Fact]
    public void With_no_environment_variable_there_is_no_sink()
    {
        var sink = WithEnvironment(null, RequestLogSink.FromEnvironment);

        sink.ShouldBeNull();
    }

    public void Dispose()
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static T WithEnvironment<T>(string? value, Func<T> read)
    {
        var previous = Environment.GetEnvironmentVariable(RequestLogSink.EnvironmentVariable);
        Environment.SetEnvironmentVariable(RequestLogSink.EnvironmentVariable, value);
        try
        {
            return read();
        }
        finally
        {
            Environment.SetEnvironmentVariable(RequestLogSink.EnvironmentVariable, previous);
        }
    }
}
