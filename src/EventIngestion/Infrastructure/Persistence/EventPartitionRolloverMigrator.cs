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

        // Order is the requirement: provisioning runs before the rollover so
        // a brand-new fab is discovered and gets its three months in the same
        // pass. Provisioning after it would leave a new fab with a partition
        // and no month beneath it, which stores nothing until the next run.
        await provisioner.ProvisionAsync(
            context, await fabs.GetFabsAsync(cancellationToken), cancellationToken);

        await rollover.RollAsync(DateTimeOffset.UtcNow, cancellationToken);
    }
}
