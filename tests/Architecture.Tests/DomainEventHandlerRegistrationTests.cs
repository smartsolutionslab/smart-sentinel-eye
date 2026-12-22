using Microsoft.Extensions.DependencyInjection;
using SmartSentinelEye.Architecture.Tests.Persistence;
using SmartSentinelEye.Shared.CQRS;

namespace SmartSentinelEye.Architecture.Tests;

public class DomainEventHandlerRegistrationTests
{
    [Theory]
    [MemberData(nameof(PostgresComposition.AllContexts), MemberType = typeof(PostgresComposition))]
    public void Every_domain_event_handler_a_context_declares_is_registered(string contextName)
    {
        List<ServiceDescriptor> registrations = [];
        using var provider = PostgresComposition.Compose(contextName, builder => registrations.AddRange(builder.Services));

        List<string> unregistered = [.. HandlersDeclaredBy(contextName)
            .Where(declared => !registrations.Any(registration =>
                registration.ServiceType == declared.Service && registration.ImplementationType == declared.Handler))
            .Select(declared => declared.Handler.FullName!)];

        unregistered.ShouldBeEmpty(
            $"{contextName} declares domain event handlers its container does not know. "
            + "The dispatcher finds no handler, so the event is dropped without a log line.");
    }

    [Fact]
    public void The_scan_finds_handlers_in_more_than_one_context()
    {
        PostgresComposition.ContextNames
            .Count(contextName => HandlersDeclaredBy(contextName).Any())
            .ShouldBeGreaterThan(1, "a scan that finds nothing would pass for every context");
    }

    private static IEnumerable<(Type Service, Type Handler)> HandlersDeclaredBy(string contextName)
    {
        var infrastructure = PostgresComposition.DbContextTypeFor(contextName).Assembly;
        var applicationName = infrastructure.GetName().Name!.Replace(".Infrastructure", ".Application", StringComparison.Ordinal);
        var application = infrastructure.GetReferencedAssemblies().Single(assembly => assembly.Name == applicationName);

        return from type in infrastructure.GetTypes().Concat(System.Reflection.Assembly.Load(application).GetTypes())
               where type is { IsClass: true, IsAbstract: false }
               from service in type.GetInterfaces()
               where service.IsGenericType && service.GetGenericTypeDefinition() == typeof(IDomainEventHandler<>)
               select (service, type);
    }
}
