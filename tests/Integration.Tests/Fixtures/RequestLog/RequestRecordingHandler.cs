using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Integration.Tests.Fixtures.RequestLog;

internal sealed class RequestRecordingHandler : DelegatingHandler
{
    private readonly RequestLogSink sink;

    internal RequestRecordingHandler(
        RequestLogSink sink,
        DistributedApplicationModel? model = null)
    {
        Ensure.That(sink).IsNotNull();

        this.sink = sink;
        Model = model;
    }

    internal RequestLogSink Sink => sink;

    internal DistributedApplicationModel? Model { get; }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        Ensure.That(request).IsNotNull();

        var scope = RequestLogScope.Current;
        if (scope is null)
        {
            RequestLogScope.CountUnscoped();
        }
        else
        {
            scope.Add(await RecordedRequest.CaptureAsync(request, cancellationToken), this);
        }

        return await base.SendAsync(request, cancellationToken);
    }
}
