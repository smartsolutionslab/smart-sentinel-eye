using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SmartSentinelEye.CameraCatalog.Application.EventHandlers;
using SmartSentinelEye.CameraCatalog.Application.Queries;
using SmartSentinelEye.CameraCatalog.Domain.Camera;
using SmartSentinelEye.CameraCatalog.Infrastructure.Persistence;
using SmartSentinelEye.ServiceDefaults;
using SmartSentinelEye.ServiceDefaults.Idempotency;
using SmartSentinelEye.ServiceDefaults.Persistence;
using SmartSentinelEye.Shared.Contracts.CameraCatalog;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.CameraCatalog.Infrastructure;

/// <summary>
/// Composition root for the Camera Catalog Infrastructure layer (ADR-0051).
///
/// Two entry points:
/// - <see cref="AddCameraCatalogPersistence"/> registers only what the
///   MigrationRunner needs: <c>DbContext</c> + <see cref="IMigrator"/>.
///   No Wolverine, no RabbitMQ, no repositories.
/// - <see cref="AddCameraCatalogInfrastructure"/> layers the full stack
///   (Wolverine + outbox + RabbitMQ + repositories + event handlers) on
///   top, for the API process.
/// </summary>
public static class CameraCatalogInfrastructureModule
{
    public const string ContextName = "camera-catalog";
    public const string OutboxSchema = "wolverine_camera_catalog";
    public const string DatabaseConnectionName = "camera-catalog-db";

    public static IHostApplicationBuilder AddCameraCatalogPersistence(this IHostApplicationBuilder builder)
    {
        Ensure.That(builder).IsNotNull();

        var connectionString = builder.GetBoundedPostgresConnectionString(DatabaseConnectionName);

        builder.Services.AddDbContextFactory<CameraCatalogDbContext>(options =>
            options.UseNpgsql(connectionString)
                .AddInterceptors(new AggregateVersionInterceptor()));

        builder.Services.AddSingleton<IMigrator, CameraCatalogMigrator>();

        return builder;
    }

    public static IHostApplicationBuilder AddCameraCatalogInfrastructure(this IHostApplicationBuilder builder)
    {
        Ensure.That(builder).IsNotNull();

        builder.AddCameraCatalogPersistence();
        builder.EnrichPostgresDbContext<CameraCatalogDbContext>();

        builder.Services.AddScoped<ICameraRepository, CameraRepository>();
        builder.Services.AddScoped<ICameraQuerySource, CameraQuerySource>();
        builder.Services.AddScoped<
            IDomainEventHandler<Domain.Camera.Events.CameraRegisteredDomainEvent>,
            CameraRegisteredDomainEventHandler>();
        builder.Services.AddScoped<
            IDomainEventHandler<Domain.Camera.Events.CameraRetiredDomainEvent>,
            CameraRetiredDomainEventHandler>();
        builder.Services.AddScoped<
            IDomainEventHandler<Domain.Camera.Events.CameraAddressChangedDomainEvent>,
            CameraAddressChangedDomainEventHandler>();
        builder.Services.AddScoped<
            IDomainEventHandler<Domain.Camera.Events.CameraRenamedDomainEvent>,
            CameraRenamedDomainEventHandler>();
        builder.Services.AddScoped<IDomainEventDispatcher, DomainEventDispatcher>();
        builder.Services.AddSingleton<IClock, SystemClock>();
        builder.Services.AddSingleton(TimeProvider.System);

        // ADR-0142. Scoped alongside the DbContext it writes through; TimeProvider
        // above drives the executor's wait for an in-flight attempt.
        builder.Services.AddScoped<IIdempotencyStore, IdempotencyStore<CameraCatalogDbContext>>();
        builder.Services.AddIdempotencyReservationSweep<CameraCatalogDbContext>();

        builder.AddWolverineForContext<CameraCatalogDbContext>(
            moduleQueuePrefix: ContextName,
            outboxSchema: OutboxSchema,
            postgresConnectionName: DatabaseConnectionName,
            // ADR-0185: camera lifecycle changes are admin changes that
            // must outlive the broker.
            durableOutboxMessageTypes:
            [
                typeof(CameraRegisteredV1),
                typeof(CameraRenamedV1),
                typeof(CameraAddressChangedV1),
                typeof(CameraRetiredV1),
                typeof(CameraAddressReadV1),
            ]);

        return builder;
    }
}
