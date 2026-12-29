using SmartSentinelEye.EventIngestion.Domain.Event;

namespace SmartSentinelEye.EventIngestion.Application.Retention;

public sealed class EventRetentionOptions
{
    public const string SectionName = "EventIngestion:Retention";

    /// <summary>
    /// How long events stay at least. Never shorter than <see cref="Event.MaximumAge"/>: an event
    /// that was removed and is sent again must be too old to be stored a second time.
    /// </summary>
    public TimeSpan Period { get; set; } = Event.MaximumAge;

    /// <summary>The wait between two runs.</summary>
    public TimeSpan Interval { get; set; } = TimeSpan.FromDays(1);
}
