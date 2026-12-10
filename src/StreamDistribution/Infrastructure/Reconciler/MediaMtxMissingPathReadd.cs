using Microsoft.Extensions.Logging;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.StreamDistribution.Domain.Stream;

namespace SmartSentinelEye.StreamDistribution.Infrastructure.Reconciler;

internal sealed class MediaMtxMissingPathReadd(ILogger logger, TimeProvider timeProvider)
{
    public Task<int> ReaddAsync(
        IRtspGateway gateway,
        IStreamSourceSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        Ensure.That(logger).IsNotNull();
        Ensure.That(timeProvider).IsNotNull();

        throw new NotImplementedException();
    }
}
