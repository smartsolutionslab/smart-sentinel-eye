using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.Shared.Kernel.Primitives;

namespace SmartSentinelEye.EventIngestion.Domain.RegisteredEventType;

public interface IRegisteredEventTypeRepository
{
    Task<Option<RegisteredEventType>> GetRegisteredAsync(
        FabIdentifier fab, Kind kind, CancellationToken cancellationToken);

    /// <summary>
    /// The highest version any retired eventType of this name in this fab reached, for the one that takes the name next.
    /// </summary>
    Task<Option<AggregateVersion>> FindReleasedVersionAsync(FabIdentifier fab, Kind kind, CancellationToken cancellationToken);

    void Add(RegisteredEventType eventType);

    Task SaveAsync(CancellationToken cancellationToken);
}
