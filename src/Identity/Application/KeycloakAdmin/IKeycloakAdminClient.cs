using SmartSentinelEye.Identity.Domain.RegisteredClient;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Identity.Application.KeycloakAdmin;

/// <summary>
/// Application-side seam over Keycloak's Admin REST API
/// (ADR-0041 + spec 008 plan §"Keycloak Admin client (HTTP impl)").
/// The Infrastructure layer wraps a hand-rolled <c>HttpClient</c>;
/// unit tests substitute <c>FakeKeycloakAdminClient</c>.
///
/// <para>
/// The implementation **must** be idempotent on
/// <see cref="CreateClientAsync"/> when called with an existing
/// <c>clientId</c> — the Identity command handlers rely on the
/// idempotency check to surface
/// <c>RegisterDeviceError.DeviceAlreadyRegistered</c> /
/// <c>EnrollKioskError.KioskAlreadyEnrolled</c> as typed
/// failures rather than letting the underlying 409 leak.
/// </para>
/// </summary>
public interface IKeycloakAdminClient
{
    /// <summary>
    /// Creates a Keycloak client + returns the just-minted
    /// client secret. Throws
    /// <see cref="KeycloakClientAlreadyExistsException"/> when a
    /// client with the same <c>clientId</c> already exists and is not
    /// eligible for replacement (the command handler maps that to a
    /// typed error). The one exception is a client that is disabled and
    /// stamped with the same <c>sse.kind</c> (and, where present,
    /// <c>sse.fab</c>) as <paramref name="representation"/> — that is a
    /// previously-disabled registration, and it is deleted and recreated
    /// instead of refused (#2728).
    /// </summary>
    Task<KeycloakClientCredentials> CreateClientAsync(
        KeycloakClientRepresentation representation,
        string fabGroupPath,
        CancellationToken cancellationToken);

    /// <summary>
    /// Generates a new client secret for the given client (used
    /// by the webhook rotation flow). Throws
    /// <see cref="KeycloakClientNotFoundException"/> when the
    /// client doesn't exist.
    /// </summary>
    Task<KeycloakClientCredentials> RotateClientSecretAsync(
        string clientId, CancellationToken cancellationToken);

    /// <summary>
    /// Like <see cref="RotateClientSecretAsync"/>, but a client that was created for another registration of the name
    /// counts as not found.
    /// </summary>
    Task<KeycloakClientCredentials> RotateWebhookClientSecretAsync(
        string clientId, WebhookIntegrationIdentifier registration, CancellationToken cancellationToken);

    /// <summary>
    /// Reads the client's existing secret without changing it — what an
    /// idempotent replay needs (ADR-0142).
    ///
    /// <para>
    /// <b>Reading rather than storing is the whole point.</b> Replaying a
    /// registration means returning the secret again, and the alternative was to
    /// persist the plaintext in our own database so it could be replayed from
    /// there. Keycloak is already the system of record for it, so this hands
    /// back what Keycloak holds and adds no second place for a secret to live.
    /// </para>
    ///
    /// <para>
    /// Distinct from <see cref="RotateClientSecretAsync"/>, and the distinction
    /// is load-bearing: rotating on a replay would hand the retry a *different*
    /// secret and silently invalidate the one the first attempt already
    /// delivered.
    /// </para>
    ///
    /// <para>
    /// Throws <see cref="KeycloakClientNotFoundException"/> when the client does
    /// not exist.
    /// </para>
    /// </summary>
    Task<KeycloakClientCredentials> ReadClientSecretAsync(
        string clientId, CancellationToken cancellationToken);

    /// <summary>
    /// Marks the Keycloak client as disabled. Idempotent — calling
    /// on an already-disabled client is a no-op.
    /// </summary>
    Task DisableClientAsync(string clientId, CancellationToken cancellationToken);

    /// <summary>
    /// Like <see cref="DisableClientAsync"/>, but leaves a client alone that was created for another registration of
    /// the name. The client id passes from one registration to the next, so it does not tell them apart.
    /// </summary>
    Task DisableWebhookClientAsync(
        string clientId, WebhookIntegrationIdentifier registration, CancellationToken cancellationToken);

    /// <summary>
    /// The names of the sub-groups directly under <paramref name="parentPath"/>
    /// — for <c>/fabs</c>, the fabs that exist (spec 019 FR-001).
    ///
    /// <para>
    /// A read, unlike everything else on this interface, and the only one whose
    /// caller is outside Identity: <c>MigrationRunner</c> composes it to decide
    /// which event partitions to provision. It stays here rather than being
    /// reimplemented there because Keycloak is Identity's to speak to, and a
    /// second client would be a second thing to get wrong.
    /// </para>
    ///
    /// <para>
    /// Returns names, not paths — <c>munich</c>, not <c>/fabs/munich</c>.
    /// </para>
    ///
    /// <para>
    /// <b>Three answers, and they are three.</b> <c>None</c> means the parent
    /// group itself is not in the realm. <c>Some</c> means it is, and carries
    /// its children — which may be none of them. Anything that leaves the
    /// question unanswered — an unreachable realm, a refused lookup, a server
    /// error — throws (spec 019 FR-011). The collection therefore never stands
    /// in for either of the other two: an empty <c>Some</c> is a group that
    /// answered, not a group that is missing and not a realm that could not be
    /// asked.
    /// </para>
    ///
    /// <para>
    /// Spelt <see cref="Option{T}"/> because this interface is Application's
    /// (ADR-0141, ADR-0048), and an absent group is exactly what that type is
    /// for. Before #2139 the absent case was flattened into an empty list, and
    /// the one caller's abort message had to hedge between two different faults
    /// with two different fixes.
    /// </para>
    /// </summary>
    Task<Option<IReadOnlyList<string>>> GetSubGroupNamesAsync(
        string parentPath, CancellationToken cancellationToken);

    /// <summary>
    /// The client ids of every kiosk **this system enrolled**.
    ///
    /// <para>
    /// Identified by the <c>sse.kind</c> attribute enrolment stamps, rather
    /// than by a naming convention written down a second time — a sweep whose
    /// idea of "a kiosk" drifts from what enrolment creates silently covers
    /// less than it appears to.
    /// </para>
    /// </summary>
    Task<IReadOnlyList<string>> GetEnrolledKioskClientIdsAsync(
        CancellationToken cancellationToken);

    /// <summary>
    /// Takes the realm's inherited privileges off a client's service account.
    ///
    /// <para>
    /// <b>Why this exists.</b> Keycloak grants every account created after the
    /// realm is imported a default composite that includes
    /// <c>offline_access</c> — the privilege that mints credentials which never
    /// expire. MigrationRunner now removes it from that composite on every boot
    /// (<see cref="RemoveRealmDefaultPrivilegeAsync"/>, ADR-0181); this strip
    /// stays as defence in depth for a realm that was not narrowed.
    /// </para>
    ///
    /// <para>
    /// <b>Idempotent.</b> An account already stripped is left alone, so a
    /// startup sweep can run on every boot and a retry after a partial failure
    /// is safe.
    /// </para>
    ///
    /// <para>
    /// <b>Only ever call this for an account enrolment created.</b> It removes
    /// every directly-assigned realm privilege; against a person's account that
    /// would be destructive.
    /// </para>
    ///
    /// <para>
    /// <b>Answers whether it changed anything</b> — <c>true</c> when the account
    /// held directly-assigned realm privileges and they were removed,
    /// <c>false</c> when it already held none. Without it a caller cannot tell a
    /// pass that repaired something from a pass that only looked, and
    /// <c>KioskPrivilegeSweep</c> reported "stripped N of N" on every start of
    /// any realm holding a kiosk (spec 132, #2169).
    /// </para>
    /// </summary>
    Task<bool> StripInheritedRealmRolesAsync(
        string clientId, CancellationToken cancellationToken);

    /// <summary>
    /// Takes <paramref name="privilege"/> out of the realm's default composite
    /// role, so no account created from now on inherits it (ADR-0181).
    /// Idempotent: the provider answers 204 when the member is already absent.
    /// </summary>
    Task RemoveRealmDefaultPrivilegeAsync(
        string privilege, CancellationToken cancellationToken);

    /// <summary>
    /// Every client carrying an <c>sse.kind</c> attribute, whatever its value.
    /// The caller filters; the adapter does not decide policy. One
    /// <c>GET /clients</c>, like <see cref="GetEnrolledKioskClientIdsAsync"/>
    /// (spec 320 plan §3).
    /// </summary>
    Task<IReadOnlyList<StampedClient>> GetStampedClientsAsync(
        CancellationToken cancellationToken);

    /// <summary>
    /// When the client's service-account user was created, by Keycloak's
    /// clock — the only creation time Keycloak records for a client.
    /// <c>None</c> when the client or its service account does not exist.
    /// Any other failure throws (spec 320 plan §3).
    /// </summary>
    Task<Option<DateTimeOffset>> GetServiceAccountCreatedAtAsync(
        string clientId, CancellationToken cancellationToken);
}

/// <summary>
/// Thrown by <see cref="IKeycloakAdminClient.CreateClientAsync"/>
/// when the requested <c>clientId</c> already exists. Mapped to
/// a typed <c>*AlreadyRegistered</c> / <c>*AlreadyEnrolled</c>
/// error at the handler.
/// </summary>
public sealed class KeycloakClientAlreadyExistsException : Exception
{
    public string ClientId { get; }

    public KeycloakClientAlreadyExistsException(string clientId)
        : base($"Keycloak client '{clientId}' already exists.")
    {
        ClientId = clientId;
    }
}

public sealed class KeycloakClientNotFoundException : Exception
{
    public string ClientId { get; }

    public KeycloakClientNotFoundException(string clientId)
        : base($"Keycloak client '{clientId}' not found.")
    {
        ClientId = clientId;
    }
}
