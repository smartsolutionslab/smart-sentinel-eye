using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SmartSentinelEye.EventIngestion.Application.Ingress;
using SmartSentinelEye.EventIngestion.Domain.DeadLetter;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Ingress;

internal sealed record UnparseableDelivery(
    DeliveryTopic Topic,
    FabIdentifier? Fab,
    RawPayload Payload,
    RejectionReason Reason);

internal sealed class ParseFailureRecorder(
    IServiceScopeFactory scopeFactory,
    IngestRetryOptions retry,
    IClock clock,
    ILogger logger) : IDisposable
{
    public Task RecordAsync(UnparseableDelivery delivery, IIngestCompletion completion)
    {
        _ = (scopeFactory, retry, clock, logger, delivery, completion);
        throw new NotImplementedException();
    }

    public Task StopAsync()
    {
        _ = logger;
        throw new NotImplementedException();
    }

    public void Dispose()
    {
    }
}
