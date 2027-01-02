using SmartSentinelEye.EventIngestion.Application.Queries;
using SmartSentinelEye.EventIngestion.Domain.DeadLetter;
using SmartSentinelEye.EventIngestion.Domain.RegisteredEventType;
using SmartSentinelEye.EventIngestion.Domain.SourceMode;
using SmartSentinelEye.EventIngestion.Domain.WebhookIntegration;
using SmartSentinelEye.Tests.Common.EntityFramework;
using EventAggregate = SmartSentinelEye.EventIngestion.Domain.Event.Event;

namespace SmartSentinelEye.EventIngestion.Application.Tests.Fakes;

/// <summary>
/// In-memory <see cref="IEventQuerySource"/> / <see cref="IDeadLetterQuerySource"/>
/// / <see cref="IWebhookIntegrationQuerySource"/> wrappers backed by
/// <see cref="AsyncQuery"/> so EF Core's async extensions
/// (<c>ToListAsync</c>, <c>FirstOrDefaultAsync</c>) work without a real
/// DbContext.
/// </summary>
internal sealed class TestEventQuerySource(IEnumerable<EventAggregate> seed) : IEventQuerySource
{
    public IQueryable<EventAggregate> Events { get; } =
        AsyncQuery.Over(seed);
}

internal sealed class TestDeadLetterQuerySource(IEnumerable<DeadLetter> seed) : IDeadLetterQuerySource
{
    public IQueryable<DeadLetter> DeadLetters { get; } = AsyncQuery.Over(seed);
}

internal sealed class TestWebhookIntegrationQuerySource(IEnumerable<WebhookIntegration> seed)
    : IWebhookIntegrationQuerySource
{
    public IQueryable<WebhookIntegration> WebhookIntegrations { get; } =
        AsyncQuery.Over(seed);
}

internal sealed class TestRegisteredEventTypeQuerySource(IEnumerable<RegisteredEventType> seed)
    : IRegisteredEventTypeQuerySource
{
    public IQueryable<RegisteredEventType> RegisteredEventTypes { get; } =
        AsyncQuery.Over(seed);
}

internal sealed class TestSourceModeQuerySource(IEnumerable<SourceMode> seed) : ISourceModeQuerySource
{
    public IQueryable<SourceMode> SourceModes { get; } = AsyncQuery.Over(seed);
}
