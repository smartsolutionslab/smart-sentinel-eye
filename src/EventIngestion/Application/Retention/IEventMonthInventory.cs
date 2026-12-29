using SmartSentinelEye.Shared.Contracts.EventIngestion;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.EventIngestion.Application.Retention;

/// <summary>The months the event store holds, per fab.</summary>
public interface IEventMonthInventory
{
    Task<IReadOnlyList<EventMonth>> ListAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Removes the month and publishes its announcement, both or neither. Use a new scope for every call.
    /// </summary>
    Task<EventMonthRemoval> RemoveAsync(
        EventMonth month,
        Option<EventMonthArchivedV1> announcement,
        CancellationToken cancellationToken);
}
