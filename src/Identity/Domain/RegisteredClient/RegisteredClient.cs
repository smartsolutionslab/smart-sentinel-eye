using SmartSentinelEye.Identity.Domain.RegisteredClient.Events;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Identity.Domain.RegisteredClient;

/// <summary>
/// Local audit + dedup record mirroring a Keycloak service-account
/// client (spec 008). Keycloak remains the system of record for
/// the credentials themselves; this aggregate carries enough state
/// to (a) prevent duplicate <c>(ClientKind, ClientId)</c>
/// registrations and (b) reconstruct who registered what when.
///
/// <para>
/// State machine: <c>Active</c> ↔ <c>Disabled</c>. <c>Rotate</c>
/// stays in <c>Active</c> and is only valid for
/// <see cref="ClientKind.WebhookIntegration"/> (FR-014).
/// </para>
/// </summary>
public sealed class RegisteredClient : AggregateRoot<RegisteredClientIdentifier>
{
    public ClientId ClientId { get; private set; } = null!;

    public ClientKind Kind { get; private set; } = null!;

    public FabIdentifier Fab { get; private set; } = null!;

    public Registration Registration { get; private set; } = null!;

    public DisabledAt? DisabledAt { get; private set; }

    public LastRotatedAt? LastRotatedAt { get; private set; }

    /// <summary>
    /// The registration this webhook client belongs to. Empty on other kinds, and on a client whose registration is not
    /// known for certain.
    /// </summary>
    public WebhookIntegrationIdentifier? WebhookIntegration { get; private set; }

    private RegisteredClient() { }

    /// <summary>
    /// Mints a new audit row in <c>Active</c> state. Raises
    /// <see cref="ClientRegisteredDomainEvent"/>.
    /// </summary>
    public static RegisteredClient Register(
        ClientId clientId,
        ClientKind kind,
        FabIdentifier fab,
        OperatorIdentifier registeredBy,
        IClock clock)
    {
        Ensure.That(clientId).IsNotNull();
        Ensure.That(kind).IsNotNull();
        Ensure.That(fab).IsNotNull();
        Ensure.That(clock).IsNotNull();

        var now = clock.UtcNow;
        RegisteredClient registered = new()
        {
            Id = RegisteredClientIdentifier.New(),
            ClientId = clientId,
            Kind = kind,
            Fab = fab,
            Registration = Registration.From(RegisteredAt.From(now), registeredBy),
        };
        registered.Raise(new ClientRegisteredDomainEvent(
            registered.Id, clientId, kind, fab, now, registeredBy));
        return registered;
    }

    /// <summary>
    /// Flips the row to <c>Disabled</c>. Idempotent —
    /// re-disabling is a no-op (no event raised). The actual
    /// Keycloak client is disabled by the command handler before
    /// this is invoked.
    /// </summary>
    public void Disable(IClock clock)
    {
        Ensure.That(clock).IsNotNull();
        if (DisabledAt is not null)
        {
            return;
        }

        DisabledAt = DisabledAt.From(clock.UtcNow);
        Raise(new ClientDisabledDomainEvent(Id, ClientId, DisabledAt.Value));
    }

    /// <summary>
    /// Records a credential rotation for a webhook integration
    /// (FR-014). Only valid while <c>Active</c> and on
    /// <see cref="ClientKind.WebhookIntegration"/>. Raises
    /// <see cref="ClientRotatedDomainEvent"/>.
    /// </summary>
    /// <summary>False as soon as either side is unknown: the client may then be that registration's.</summary>
    public bool BelongsToAnotherRegistrationThan(Option<WebhookIntegrationIdentifier> registration) =>
        WebhookIntegration is { } assigned && registration.HasValue && assigned != registration.Value;

    public void AssignTo(WebhookIntegrationIdentifier webhookIntegration)
    {
        if (Kind != ClientKind.WebhookIntegration)
        {
            throw new InvalidOperationException(
                $"Only a WebhookIntegration client belongs to a registration; got {Kind}.");
        }

        // A client handed on would keep the tokens of the registration before valid.
        if (WebhookIntegration is { } assigned && assigned != webhookIntegration)
        {
            throw new InvalidOperationException(
                $"Client {Id} belongs to registration {assigned} and cannot be handed to {webhookIntegration}.");
        }

        WebhookIntegration = webhookIntegration;
    }

    public void Rotate(IClock clock)
    {
        Ensure.That(clock).IsNotNull();
        if (DisabledAt is not null)
        {
            throw new InvalidOperationException(
                $"Cannot rotate disabled client {Id}; re-register instead.");
        }
        if (Kind != ClientKind.WebhookIntegration)
        {
            throw new InvalidOperationException(
                $"Rotate is only valid for WebhookIntegration clients; got {Kind}.");
        }
        LastRotatedAt = LastRotatedAt.From(clock.UtcNow);
        Raise(new ClientRotatedDomainEvent(Id, ClientId, LastRotatedAt.Value));
    }
}
