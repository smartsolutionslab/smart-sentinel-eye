namespace SmartSentinelEye.Integration.Tests.Fixtures.RequestLog;

internal sealed class RequestLogSink(string path)
{
    internal const string EnvironmentVariable = "INTEGRATION_REQUEST_LOG";

    internal string Path { get; } = path;

    internal static RequestLogSink? FromEnvironment() => null;

    internal void Append(IReadOnlyCollection<string> lines)
    {
        // Declared so its tests compile; it writes nothing yet.
        _ = Path;
    }
}
