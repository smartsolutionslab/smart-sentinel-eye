using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.SystemVariables.Domain.Variable.Events;

namespace SmartSentinelEye.SystemVariables.Domain.Variable;

/// <summary>
/// Aggregate root for a system variable (spec 005). Plain CRUD per
/// ADR-0009 — no event sourcing, no revision chain. State machine is
/// two-state: <c>Defined</c> → <c>Archived</c>; the value can flip
/// between <c>Unset</c> and a typed case while the variable stays
/// <c>Defined</c>.
///
/// <para>
/// Name uniqueness across non-Archived variables is enforced by the
/// Application layer's repository lookup (FR-006 sibling rule;
/// archived names are released for re-use).
/// </para>
/// </summary>
public sealed class Variable : AggregateRoot<VariableIdentifier>
{
    /// <summary>
    /// The fab this variable belongs to (spec 014). Fixed at creation: a
    /// variable is never moved between fabs, because doing so would silently
    /// repoint every overlay resolving it. Relocating means re-defining.
    ///
    /// <para>
    /// Load-bearing for resolution, not only for access. Before this existed,
    /// one fab's value change overwrote the variable every fab read (#1310).
    /// </para>
    /// </summary>
    public FabIdentifier Fab { get; private set; } = null!;

    public VariableName Name { get; private set; } = null!;

    public VariableType Type { get; private set; } = null!;

    public VariableValue Value { get; private set; } = null!;

    public VariableState State { get; private set; } = null!;

    /// <summary>
    /// Non-null when <see cref="Type"/> is <c>Boolean</c>; null otherwise.
    /// Carries the truthy/falsy render strings used by the resolver.
    /// </summary>
    public BooleanLabels? BooleanLabels { get; private set; }

    public Creation Creation { get; private set; } = null!;

    private Variable() { }

    /// <summary>
    /// Mints a new variable in <c>Defined</c> state. Raises a
    /// <see cref="VariableDefinedDomainEvent"/>, and with an initial value a
    /// <see cref="VariableValueChangedDomainEvent"/> as well.
    /// </summary>
    public static Variable Define(
        FabIdentifier fab,
        VariableName name,
        VariableType type,
        VariableValue? initialValue,
        BooleanLabels? booleanLabels,
        OperatorIdentifier definedBy,
        IClock clock)
    {
        Ensure.That(fab).IsNotNull();
        Ensure.That(name).IsNotNull();
        Ensure.That(type).IsNotNull();
        Ensure.That(clock).IsNotNull();

        if (type == VariableType.Boolean && booleanLabels is null)
        {
            throw new InvalidOperationException(
                "BooleanLabels are required when defining a Boolean variable.");
        }
        if (type != VariableType.Boolean && booleanLabels is not null)
        {
            throw new InvalidOperationException(
                "BooleanLabels can only be set on Boolean variables.");
        }

        var value = initialValue ?? VariableValue.Unset.Instance;
        EnsureValueMatchesType(type, value);

        var now = clock.UtcNow;
        Variable variable = new()
        {
            Id = VariableIdentifier.New(),
            Fab = fab,
            Name = name,
            Type = type,
            Value = value,
            State = VariableState.Defined,
            BooleanLabels = booleanLabels,
            Creation = Creation.From(CreatedAt.From(now), definedBy),
        };
        variable.Raise(new VariableDefinedDomainEvent(variable.Id, fab, name, type, now, definedBy));

        // A tile that already shows the name's placeholder learns the value only from this event.
        if (value is not VariableValue.Unset)
        {
            variable.Raise(new VariableValueChangedDomainEvent(
                variable.Id, fab, name, type, value, now, definedBy, booleanLabels, Option<DateTimeOffset>.None));
        }

        return variable;
    }

    /// <summary>
    /// Replaces the current value. Must match the variable's declared
    /// type. Only callable while <c>Defined</c>.
    /// </summary>
    /// <param name="rootIngestedAt">
    /// When the plant-floor event that caused this set was accepted, when there
    /// was one. Stamped onto the raised event and stored nowhere: no invariant
    /// reads it, exactly as <paramref name="clock"/> exists only to stamp
    /// <c>ChangedAt</c>. It has to pass through here because the event is raised
    /// here, and because the leg it opens is closed in another context (#2173).
    /// </param>
    public void SetValue(
        VariableValue value,
        OperatorIdentifier changedBy,
        IClock clock,
        Option<DateTimeOffset> rootIngestedAt)
    {
        Ensure.That(value).IsNotNull();
        Ensure.That(clock).IsNotNull();
        if (State != VariableState.Defined)
        {
            throw new InvalidOperationException(
                $"Variable {Id} is {State}; only Defined variables accept value updates.");
        }
        EnsureValueMatchesType(Type, value);
        Value = value;
        Raise(new VariableValueChangedDomainEvent(
            Id, Fab, Name, Type, value, clock.UtcNow, changedBy, BooleanLabels, rootIngestedAt));
    }

    /// <summary>
    /// Archives the variable. Idempotent on Archived (no event raised).
    /// </summary>
    public void Archive(OperatorIdentifier archivedBy, IClock clock)
    {
        Ensure.That(clock).IsNotNull();
        if (State == VariableState.Archived)
        {
            return;
        }

        State = VariableState.Archived;
        Value = VariableValue.Unset.Instance;
        Raise(new VariableArchivedDomainEvent(Id, Fab, Name, clock.UtcNow, archivedBy));
    }

    private static void EnsureValueMatchesType(VariableType type, VariableValue value)
    {
        if (value is VariableValue.Unset)
        {
            return;
        }

        var matches = (type, value) switch
        {
            _ when type == VariableType.String && value is VariableValue.StringValue => true,
            _ when type == VariableType.Number && value is VariableValue.NumberValue => true,
            _ when type == VariableType.Boolean && value is VariableValue.BooleanValue => true,
            _ => false,
        };
        if (!matches)
        {
            throw new ArgumentException(
                $"Value case {value.GetType().Name} does not match type {type}.",
                nameof(value));
        }
    }
}
