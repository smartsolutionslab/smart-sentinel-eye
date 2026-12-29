using SmartSentinelEye.EventIngestion.Domain.Event;

namespace SmartSentinelEye.EventIngestion.Application.Retention;

/// <summary>One UTC day of one fab's events, by arrival.</summary>
public sealed record EventDay(FabIdentifier Fab, DateOnly Date)
{
    public DateTimeOffset Start => new(Date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

    public DateTimeOffset End => Start.AddDays(1);
}
