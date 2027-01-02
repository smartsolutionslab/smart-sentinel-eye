using System.Collections.Concurrent;
using SmartSentinelEye.Shared.CQRS;

namespace SmartSentinelEye.Tests.Common.Fakes;

/// <summary>Records what was published, in order, for a test to assert on.</summary>
public sealed class FakeEventBus : IEventBus
{
    private readonly ConcurrentQueue<object> published = new();

    /// <summary>What had been published when this was read; later events do not change it.</summary>
    public IReadOnlyList<object> Published => published.ToArray();

    public Task PublishAsync<TEvent>(TEvent integrationEvent, CancellationToken cancellationToken = default)
        where TEvent : notnull
    {
        published.Enqueue(integrationEvent);
        return Task.CompletedTask;
    }
}
