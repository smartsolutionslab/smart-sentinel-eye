using SmartSentinelEye.Shared.Kernel.Primitives;

namespace SmartSentinelEye.Shared.Kernel;

/// <summary>
/// Aggregate root base per ADR-0045 + ADR-0043. Carries the version field for
/// optimistic concurrency and the in-flight domain-event list.
/// </summary>
public abstract class AggregateRoot<TIdentifier> : IVersionedAggregate
    where TIdentifier : struct, IStronglyTypedId<Guid>
{
    private readonly List<IDomainEvent> pendingEvents = [];

    public TIdentifier Id { get; protected set; }

    public AggregateVersion Version { get; protected set; } = AggregateVersion.Initial;

    public IReadOnlyList<IDomainEvent> PendingEvents => pendingEvents;

    /// <summary>
    /// Continues the versions of an aggregate that gave up this one's name. Started at 0 again, a caller
    /// still holding a version of the old one would pass the version check of the new one.
    /// </summary>
    public void ContinueAfter(AggregateVersion released)
    {
        Ensure.That(released).IsNotNull();
        Version = AggregateVersion.From(released.Value + 1);
    }

    protected void Raise(IDomainEvent domainEvent) => pendingEvents.Add(domainEvent);

    public void ClearPendingEvents() => pendingEvents.Clear();
}
