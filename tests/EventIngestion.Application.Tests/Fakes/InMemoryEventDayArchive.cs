using SmartSentinelEye.EventIngestion.Application.Retention;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.EventIngestion.Application.Tests.Fakes;

public sealed class InMemoryEventDayArchive : IEventDayArchive
{
    private readonly Dictionary<EventDay, long> recorded = [];

    public List<EventDay> Written { get; } = [];

    public HashSet<FabIdentifier> FailingFabs { get; } = [];

    public bool Unreachable { get; set; }

    /// <summary>Events a write loses on the way without noticing.</summary>
    public int LostPerWrite { get; set; }

    public long? this[EventDay day]
    {
        get => recorded.TryGetValue(day, out var count) ? count : null;
        set => recorded[day] = value!.Value;
    }

    public Task<Option<long>> RecordedCountAsync(EventDay day, CancellationToken cancellationToken)
    {
        FailIfAsked(day);
        return Task.FromResult(recorded.TryGetValue(day, out var count) ? Option<long>.Some(count) : Option<long>.None);
    }

    public async Task<long> WriteAsync(
        EventDay day,
        IAsyncEnumerable<ArchivedEvent> events,
        CancellationToken cancellationToken)
    {
        FailIfAsked(day);
        long count = await events.CountAsync(cancellationToken);
        if (count == 0)
        {
            return 0;
        }

        Written.Add(day);
        recorded[day] = count - LostPerWrite;
        return recorded[day];
    }

    public EventArchiveLocation LocationOf(EventMonth month) =>
        new("event-archive", $"{month.Fab.Value}/{month.FirstDay:yyyy-MM}");

    private void FailIfAsked(EventDay day)
    {
        if (Unreachable)
        {
            throw new EventArchiveUnreachableException(new IOException("connection refused"));
        }

        if (FailingFabs.Contains(day.Fab))
        {
            throw new IOException("the write failed");
        }
    }
}
