using Microsoft.EntityFrameworkCore;
using SmartSentinelEye.EventIngestion.Application.Ingress;
using SmartSentinelEye.ServiceDefaults;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Persistence;

/// <summary>
/// Boot pass of the monthly-partition rollover: provisions every fab the
/// realm knows, then rolls the months (<see cref="EventPartitionRollover"/>)
/// so a brand-new fab gets storage in the same run. The recurring pass lives
/// in <see cref="EventPartitionRolloverHostedService"/>.
/// </summary>
public sealed class EventPartitionRolloverMigrator(
    IDbContextFactory<EventIngestionDbContext> dbContextFactory,
    IProvisionedFabSource fabs,
    FabPartitionProvisioner provisioner,
    EventPartitionRollover rollover) : IMigrator
{
    public string ContextName => "EventIngestion.PartitionRollover";

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        await using var context =
            await dbContextFactory.CreateDbContextAsync(cancellationToken);

        // Order is the requirement. Every fab
        // that exists gets its partition BEFORE discovery runs, so the rollover
        // below finds a brand-new fab and gives it this month and next in the
        // same pass. Provisioning after the rollover would leave a new fab with
        // a partition and no month beneath it — which stores exactly as little
        // as no partition at all, and would not fix itself until the next run.
        await provisioner.ProvisionAsync(
            context, await fabs.GetFabsAsync(cancellationToken), cancellationToken);

        await rollover.RollAsync(DateTimeOffset.UtcNow, cancellationToken);
    }
}
