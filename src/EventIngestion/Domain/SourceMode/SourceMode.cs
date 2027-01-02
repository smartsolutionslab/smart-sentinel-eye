using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.EventIngestion.Domain.SourceMode.Events;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.EventIngestion.Domain.SourceMode;

/// <summary>
/// Aggregate root declaring the event-type admission policy for one
/// <c>(fab, Source)</c> pair (decision 018, spec.md FR-001/FR-002). Not a
/// column on <c>RegisteredEventType</c>, which is keyed <c>(fab, kind)</c>
/// and carries no <see cref="Source"/>; not a field on <c>WebhookIntegration</c>,
/// which is a credential that MQTT and manual ingress never touch
/// (spec.md §9 A1).
/// </summary>
public sealed class SourceMode : AggregateRoot<SourceModeIdentifier>
{
    public FabIdentifier Fab { get; private set; } = null!;

    public Source Source { get; private set; } = null!;

    public EventTypeMode Mode { get; private set; } = null!;

    public Declaration Declaration { get; private set; } = null!;

    public UndeclaredAt? UndeclaredAt { get; private set; }

    private SourceMode() { }

    /// <summary>
    /// Mints a new declaration. Raises <see cref="SourceModeDeclaredDomainEvent"/>.
    /// </summary>
    public static SourceMode Declare(
        FabIdentifier fab, Source source, EventTypeMode mode, OperatorIdentifier declaredBy, IClock clock)
    {
        Ensure.That(fab).IsNotNull();
        Ensure.That(source).IsNotNull();
        Ensure.That(mode).IsNotNull();
        Ensure.That(clock).IsNotNull();

        var now = clock.UtcNow;
        var declaredAt = DeclaredAt.From(now);
        SourceMode sourceMode = new()
        {
            Id = SourceModeIdentifier.New(),
            Fab = fab,
            Source = source,
            Mode = mode,
            Declaration = Declaration.From(declaredAt, declaredBy),
        };

        sourceMode.Raise(new SourceModeDeclaredDomainEvent(sourceMode.Id, fab, source, mode, now, declaredBy));

        return sourceMode;
    }

    /// <summary>
    /// Changes the declared mode. Idempotent by early return when the mode is
    /// unchanged (spec.md FR-011): no event, no field assignment, so the
    /// version does not bump.
    /// </summary>
    public void Change(EventTypeMode mode, OperatorIdentifier changedBy, IClock clock)
    {
        Ensure.That(mode).IsNotNull();
        Ensure.That(clock).IsNotNull();

        if (mode == Mode)
        {
            return; // idempotent
        }

        var previousMode = Mode;
        var now = clock.UtcNow;
        Mode = mode;
        Declaration = Declaration.From(DeclaredAt.From(now), changedBy);

        Raise(new SourceModeChangedDomainEvent(Id, Fab, Source, previousMode, mode, now, changedBy));
    }

    /// <summary>
    /// Returns this pair to undeclared (spec 317, #2325, FR-013, US4). Raises
    /// <see cref="SourceModeUndeclaredDomainEvent"/> naming the mode it was
    /// declared at. The row stays, so the pair's next declaration can continue its versions.
    /// </summary>
    public void Undeclare(OperatorIdentifier undeclaredBy, IClock clock)
    {
        Ensure.That(clock).IsNotNull();

        var now = clock.UtcNow;
        UndeclaredAt = UndeclaredAt.From(now);
        Raise(new SourceModeUndeclaredDomainEvent(Id, Fab, Source, Mode, now, undeclaredBy));
    }
}
