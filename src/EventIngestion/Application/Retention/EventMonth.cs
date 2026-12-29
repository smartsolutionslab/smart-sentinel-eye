using SmartSentinelEye.EventIngestion.Domain.Event;

namespace SmartSentinelEye.EventIngestion.Application.Retention;

/// <summary>One calendar month (UTC) of one fab's events, by arrival: what leaves the event store as a whole.</summary>
public sealed record EventMonth(FabIdentifier Fab, DateOnly FirstDay)
{
    public DateTimeOffset Start => new(FirstDay.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

    public DateTimeOffset End => Start.AddMonths(1);

    public IReadOnlyList<EventDay> ListDays() =>
        [.. Enumerable.Range(0, DateTime.DaysInMonth(FirstDay.Year, FirstDay.Month))
            .Select(offset => new EventDay(Fab, FirstDay.AddDays(offset)))];
}
