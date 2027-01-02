using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.Shared.Kernel.Primitives;

namespace SmartSentinelEye.AuditObservability.Domain.AuditEvent;

/// <summary>
/// Identity of the principal that triggered the audited event
/// (spec 009 FR-007). For interactive callers it carries the
/// Keycloak <c>sub</c> claim's Guid; for system-emitted events
/// (background reconcilers, the retention worker itself) it
/// resolves to <see cref="System"/>, a singleton wrapping
/// <see cref="Guid.Empty"/>.
/// </summary>
public sealed record ActorIdentifier : IValueObject<Guid>
{
    /// <summary>System-emitted events. Distinguished from human callers via <see cref="IsSystem"/>.</summary>
    public static ActorIdentifier System { get; } = new(Guid.Empty);

    public Guid Value { get; }

    public bool IsSystem => Value == Guid.Empty;

    private ActorIdentifier(Guid value) => Value = value;

    public static ActorIdentifier From(Guid value)
    {
        Ensure.That(value).IsNotEmpty($"cannot be empty for a human caller; use {nameof(ActorIdentifier)}.{nameof(System)} for system events.");

        return new ActorIdentifier(value);
    }

    /// <summary>A search may name the system by the empty identifier its rows carry.</summary>
    public static ActorIdentifier FromFilter(Guid value) => value == Guid.Empty ? System : From(value);

    public sealed override string ToString() => Value.ToString();
}
