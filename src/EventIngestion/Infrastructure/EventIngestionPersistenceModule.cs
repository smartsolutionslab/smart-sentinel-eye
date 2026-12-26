using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SmartSentinelEye.EventIngestion.Infrastructure.Persistence;
using SmartSentinelEye.ServiceDefaults;
using SmartSentinelEye.ServiceDefaults.Persistence;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.EventIngestion.Infrastructure;

/// <summary>
/// Slim persistence-only composition for the EventIngestion context.
/// Used by the MigrationRunner (ADR-0067) which doesn't need
/// Wolverine, hosted services, or the MQTT subscriber — just the
/// DbContext + IMigrator.
/// </summary>
public static class EventIngestionPersistenceModule
{
    public const string DatabaseConnectionName = "event-ingestion-db";

    public static IHostApplicationBuilder AddEventIngestionPersistence(this IHostApplicationBuilder builder)
    {
        Ensure.That(builder).IsNotNull();

        var connectionString = builder.GetBoundedPostgresConnectionString(DatabaseConnectionName);

        builder.Services.AddDbContextFactory<EventIngestionDbContext>(options =>
            options.UseNpgsql(connectionString)
                .AddInterceptors(new AggregateVersionInterceptor())
                .ConfigureWarnings(LeaveFailuresToTheCaller));

        builder.Services.AddSingleton<IMigrator, EventIngestionMigrator>();
        builder.Services.AddSingleton<FabPartitionProvisioner>();
        builder.Services.AddSingleton<EventPartitionRollover>();

        // EventPartitionRollover is registered here because both hosts need it.
        // EventPartitionRolloverMigrator is NOT: it needs an IProvisionedFabSource
        // — the realm's list of fabs — which only MigrationRunner can supply,
        // because the realm belongs to Identity and no context may reference
        // another. Registering it here would leave every Api host holding a
        // singleton it cannot construct.
        //
        // It still runs after the EF migrations: MigrationRunner registers it
        // last, and runs IMigrator instances in registration order (ADR-0067).

        return builder;
    }

    // Every caller logs or answers its own failure. EF Core's extra errors, repeated on each retry, bury that one line.
    private static void LeaveFailuresToTheCaller(WarningsConfigurationBuilder warnings) =>
        warnings.Log(
            (RelationalEventId.ConnectionError, LogLevel.Debug),
            (RelationalEventId.CommandError, LogLevel.Debug),
            (CoreEventId.QueryIterationFailed, LogLevel.Debug),
            (CoreEventId.SaveChangesFailed, LogLevel.Debug));
}
