using System.IO;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Integration.Tests.Fixtures.RequestLog;

internal sealed class RequestLogSink(string path)
{
    internal const string EnvironmentVariable = "INTEGRATION_REQUEST_LOG";

    private static readonly object Gate = new();

    internal string Path { get; } = path;

    internal static RequestLogSink? FromEnvironment()
    {
        var path = Environment.GetEnvironmentVariable(EnvironmentVariable);

        return string.IsNullOrWhiteSpace(path) ? null : new RequestLogSink(path);
    }

    // Tests end concurrently and share one file per shard.
    internal void Append(IReadOnlyCollection<string> lines)
    {
        Ensure.That(lines).IsNotNull();

        var directory = System.IO.Path.GetDirectoryName(Path);
        lock (Gate)
        {
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.AppendAllLines(Path, lines);
        }
    }
}
