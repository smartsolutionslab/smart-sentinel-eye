using Microsoft.Extensions.DependencyInjection;
using SmartSentinelEye.CameraCatalog.Infrastructure.Persistence;
using SmartSentinelEye.ServiceDefaults.Idempotency;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Architecture.Tests.Persistence;

/// <summary>
/// Characterisation of what <c>AddCameraCatalogInfrastructure</c> registers, and in what order:
/// every descriptor mentioning a <c>SmartSentinelEye.CameraCatalog.*</c> type, plus the shared
/// services the module registers. EF Core, Wolverine and JasperFx plumbing and any total count are
/// left out because they move with package bumps.
/// </summary>
public class CameraCatalogRegistrationCharacterisationTests
{
    private const string ContextAssemblyPrefix = "SmartSentinelEye.CameraCatalog.";

    private static readonly Type[] SharedServicesTheModuleRegisters =
    [
        typeof(IClock),
        typeof(IDomainEventDispatcher),
        typeof(TimeProvider),
        typeof(IIdempotencyStore),
    ];

    private static readonly string[] FrameworkNamespacePrefixes =
    [
        "Microsoft.EntityFrameworkCore",
        "JasperFx",
        "Wolverine",
    ];

    private static readonly string[] ExpectedRegistrations =
    [
        "Scoped CameraCatalogDbContext -> factory",
        "Singleton IMigrator -> CameraCatalogMigrator",
        "Scoped ICameraRepository -> CameraRepository",
        "Scoped ICameraQuerySource -> CameraQuerySource",
        "Scoped IDomainEventHandler<CameraRegisteredDomainEvent> -> CameraRegisteredDomainEventHandler",
        "Scoped IDomainEventHandler<CameraRetiredDomainEvent> -> CameraRetiredDomainEventHandler",
        "Scoped IDomainEventHandler<CameraAddressChangedDomainEvent> -> CameraAddressChangedDomainEventHandler",
        "Scoped IDomainEventHandler<CameraRenamedDomainEvent> -> CameraRenamedDomainEventHandler",
        "Scoped IDomainEventDispatcher -> DomainEventDispatcher",
        "Singleton IClock -> SystemClock",
        "Singleton TimeProvider -> instance of SystemTimeProvider",
        "Scoped IIdempotencyStore -> IdempotencyStore<CameraCatalogDbContext>",
        "Singleton IHostedService -> IdempotencyReservationSweepHostedService<CameraCatalogDbContext>",
        "Scoped IEventBus -> OutboxEventBus<CameraCatalogDbContext>",
        "Scoped ITransactionalCommit -> OutboxTransactionalCommit<CameraCatalogDbContext>",
    ];

    private static ServiceDescriptor[] CaptureComposedRegistrations()
    {
        List<ServiceDescriptor> captured = [];
        using var provider = PostgresComposition.Compose(
            "camera-catalog",
            builder => captured = [.. builder.Services]);
        return [.. captured];
    }

    private static bool MentionsContext(Type? type)
    {
        if (type is null)
        {
            return false;
        }

        if (type.Assembly.GetName().Name?.StartsWith(ContextAssemblyPrefix, StringComparison.Ordinal) == true)
        {
            return true;
        }

        return type.IsGenericType && type.GetGenericArguments().Any(MentionsContext);
    }

    private static bool IsFrameworkPlumbing(Type serviceType) =>
        FrameworkNamespacePrefixes.Any(
            prefix => serviceType.Namespace?.StartsWith(prefix, StringComparison.Ordinal) == true);

    private static bool IsPinned(ServiceDescriptor descriptor)
    {
        if (SharedServicesTheModuleRegisters.Contains(descriptor.ServiceType))
        {
            return true;
        }

        if (IsFrameworkPlumbing(descriptor.ServiceType))
        {
            return false;
        }

        return MentionsContext(descriptor.ServiceType) || MentionsContext(descriptor.ImplementationType);
    }

    private static string Name(Type type)
    {
        if (!type.IsGenericType)
        {
            return type.Name;
        }

        var arguments = string.Join(", ", type.GetGenericArguments().Select(Name));
        var name = type.Name[..type.Name.IndexOf('`', StringComparison.Ordinal)];
        return $"{name}<{arguments}>";
    }

    private static string Implementation(ServiceDescriptor descriptor)
    {
        if (descriptor.ImplementationType is not null)
        {
            return Name(descriptor.ImplementationType);
        }

        if (descriptor.ImplementationInstance is not null)
        {
            return $"instance of {Name(descriptor.ImplementationInstance.GetType())}";
        }

        return "factory";
    }

    private static string Render(ServiceDescriptor descriptor) =>
        $"{descriptor.Lifetime} {Name(descriptor.ServiceType)} -> {Implementation(descriptor)}";

    [Fact]
    public void The_camera_catalog_registrations_are_these_in_this_order()
    {
        var registrations = CaptureComposedRegistrations()
            .Where(IsPinned)
            .Select(Render)
            .ToArray();

        registrations.ShouldBe(ExpectedRegistrations);
    }

    [Fact]
    public void The_db_context_factory_is_a_singleton_and_the_db_context_is_scoped()
    {
        var registrations = CaptureComposedRegistrations();

        registrations
            .Single(descriptor => descriptor.ServiceType == typeof(Microsoft.EntityFrameworkCore.IDbContextFactory<CameraCatalogDbContext>))
            .Lifetime.ShouldBe(ServiceLifetime.Singleton);
        registrations
            .Single(descriptor => descriptor.ServiceType == typeof(CameraCatalogDbContext))
            .Lifetime.ShouldBe(ServiceLifetime.Scoped);
    }
}
