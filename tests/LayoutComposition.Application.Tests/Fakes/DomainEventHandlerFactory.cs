using Microsoft.Extensions.DependencyInjection;
using SmartSentinelEye.Shared.CQRS;

namespace SmartSentinelEye.LayoutComposition.Application.Tests.Fakes;

/// <summary>
/// Builds a domain-event handler the way production does, through DI, so a test
/// does not name the handler's constructor parameters.
/// </summary>
public static class DomainEventHandlerFactory
{
    public static T Create<T>(IEventBus bus, FakeLayoutLifecycleBroadcaster broadcaster)
        where T : class
    {
        var provider = new ServiceCollection()
            .AddSingleton<IEventBus>(bus)
            .AddSingleton<ILayoutLifecycleBroadcaster>(broadcaster)
            .BuildServiceProvider();

        return ActivatorUtilities.CreateInstance<T>(provider);
    }
}
