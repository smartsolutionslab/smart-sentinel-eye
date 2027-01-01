using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.Shared.Kernel.Primitives;

namespace SmartSentinelEye.Identity.Domain.RegisteredClient;

/// <summary>
/// Which registration of a webhook integration a client was made for, as EventIngestion identifies it. The name does not
/// say: a revoked name can be registered again.
/// </summary>
public readonly record struct WebhookIntegrationIdentifier(Guid Value) : IStronglyTypedId<Guid>, IComparable<WebhookIntegrationIdentifier>
{
    public static WebhookIntegrationIdentifier From(Guid value)
    {
        Ensure.That(value).IsNotEmpty();
        return new(value);
    }

    public static implicit operator Guid(WebhookIntegrationIdentifier id) => id.Value;

    /// <summary>Orders by the underlying Guid v7 so EF ordering and in-memory sorts agree.</summary>
    public int CompareTo(WebhookIntegrationIdentifier other) => Value.CompareTo(other.Value);

    public static bool operator <(WebhookIntegrationIdentifier left, WebhookIntegrationIdentifier right) => left.CompareTo(right) < 0;
    public static bool operator <=(WebhookIntegrationIdentifier left, WebhookIntegrationIdentifier right) => left.CompareTo(right) <= 0;
    public static bool operator >(WebhookIntegrationIdentifier left, WebhookIntegrationIdentifier right) => left.CompareTo(right) > 0;
    public static bool operator >=(WebhookIntegrationIdentifier left, WebhookIntegrationIdentifier right) => left.CompareTo(right) >= 0;

    public override string ToString() => Value.ToString();
}
