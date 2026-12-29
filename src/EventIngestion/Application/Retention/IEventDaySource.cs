namespace SmartSentinelEye.EventIngestion.Application.Retention;

/// <summary>Reads the days that are to leave the event store.</summary>
public interface IEventDaySource
{
    Task<long> CountAsync(EventDay day, CancellationToken cancellationToken);

    /// <summary>The day's events in order of arrival, without holding a transaction open.</summary>
    IAsyncEnumerable<ArchivedEvent> ReadAsync(EventDay day, CancellationToken cancellationToken);
}
