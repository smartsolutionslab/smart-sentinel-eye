using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.Shared.Kernel;
using EventAggregate = SmartSentinelEye.EventIngestion.Domain.Event.Event;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Persistence;

public sealed class EventKey
{
    private EventKey()
    {
        Fab = default!;
        Event = default!;
        IngestedAt = default!;
    }

    private EventKey(FabIdentifier fab, EventIdentifier @event, IngestedAt ingestedAt)
    {
        Fab = fab;
        Event = @event;
        IngestedAt = ingestedAt;
    }

    public FabIdentifier Fab { get; private set; }

    public EventIdentifier Event { get; private set; }

    public IngestedAt IngestedAt { get; private set; }

    public static EventKey For(EventAggregate @event)
    {
        Ensure.That(@event).IsNotNull();
        return new(@event.Fab, @event.Id, @event.IngestedAt);
    }
}
