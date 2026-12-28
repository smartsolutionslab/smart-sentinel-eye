using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Ingress;

/// <summary>
/// Reports an ingest that has stopped taking or storing events. Per ADR-0154 it is Degraded, never Unhealthy, asks no
/// dependency, and names none.
/// </summary>
public sealed class IngestHealthCheck(IngestProgress progress) : IHealthCheck
{
    /// <summary>Longer than a reconnect after the largest backoff, so a broker restart is not reported.</summary>
    public static readonly TimeSpan ToleratedStandstill = TimeSpan.FromMinutes(1);

    public Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(Assess(progress.NotListeningFor, progress.NothingReleasedFor));

    private static HealthCheckResult Assess(TimeSpan notListening, TimeSpan nothingReleased)
    {
        List<string> standstills = [];
        if (notListening > ToleratedStandstill)
        {
            standstills.Add($"No events have been received for {notListening.TotalSeconds:F0} s: the service is not subscribed.");
        }

        if (nothingReleased > ToleratedStandstill)
        {
            standstills.Add($"Events are waiting and none has been stored for {nothingReleased.TotalSeconds:F0} s.");
        }

        return standstills.Count == 0
            ? HealthCheckResult.Healthy("Events are taken and stored.")
            : HealthCheckResult.Degraded(string.Join(' ', standstills));
    }
}
