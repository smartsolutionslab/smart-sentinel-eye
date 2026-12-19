using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Integration.Tests.Fixtures.RequestLog;

internal sealed class RequestRecordingHandler : DelegatingHandler
{
    private readonly RequestLogSink sink;

    internal RequestRecordingHandler(RequestLogSink sink)
    {
        Ensure.That(sink).IsNotNull();

        this.sink = sink;
    }

    internal RequestLogSink Sink => sink;
}
