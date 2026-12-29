using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.EventIngestion.Application.Retention;

/// <summary>
/// The archive of days that left, or are about to leave, the event store.
/// Throws <see cref="EventArchiveUnreachableException"/> when it does not answer.
/// </summary>
public interface IEventDayArchive
{
    /// <summary>How many events the day's archive holds; none unless that archive is complete.</summary>
    Task<Option<long>> RecordedCountAsync(EventDay day, CancellationToken cancellationToken);

    /// <summary>
    /// Writes the day anew and returns how many events it holds. A day without events leaves no archive.
    /// </summary>
    Task<long> WriteAsync(EventDay day, IAsyncEnumerable<ArchivedEvent> events, CancellationToken cancellationToken);

    EventArchiveLocation LocationOf(EventMonth month);
}
