using Microsoft.Extensions.Logging;
using SmartSentinelEye.EventIngestion.Application.Ingress;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Ingress;

/// <summary>
/// Acknowledges only on the connection that delivered. A packet identifier means something to the broker only on
/// the connection it was sent on, so a late acknowledgement would release whatever that identifier names there.
/// A skipped acknowledgement is not lost: the broker resends the delivery, and ingestion absorbs the duplicate.
/// </summary>
internal sealed class ConnectionBoundCompletion(
    IIngestCompletion inner,
    ParseFailureRecorder connections,
    long captured,
    string topic,
    ILogger logger) : IIngestCompletion
{
    public Task StoredAsync(CancellationToken cancellationToken) =>
        SendAsync(() => inner.StoredAsync(cancellationToken));

    public Task AbandonedAsync(CancellationToken cancellationToken) =>
        SendAsync(() => inner.AbandonedAsync(cancellationToken));

    private async Task SendAsync(Func<Task> send)
    {
        if (!await connections.SendOnConnectionAsync(captured, send))
        {
            logger.AcknowledgementSkippedAfterReconnect(topic);
        }
    }
}
