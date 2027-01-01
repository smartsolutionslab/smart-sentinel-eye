using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.Shared.Kernel.Primitives;

namespace SmartSentinelEye.Identity.Domain.RegisteredClient;

/// <summary>
/// Registered-client repository contract (ADR-0041).
/// <see cref="GetByClientIdAsync"/> ignores Disabled rows so a
/// re-registration after disable returns <c>None</c> and the
/// caller can mint a fresh Keycloak client.
/// </summary>
public interface IRegisteredClientRepository
{
    Task<Option<RegisteredClient>> GetByIdentifierAsync(
        RegisteredClientIdentifier identifier, CancellationToken cancellationToken);

    Task<Option<RegisteredClient>> GetByClientIdAsync(
        ClientId clientId, CancellationToken cancellationToken);

    /// <summary>
    /// Scoped to <paramref name="fab"/> in the predicate itself, mirroring
    /// <c>ICameraRepository.GetWithinFabAsync</c> (ADR-0091): a client
    /// enrolled in a different fab is never materialised, so a caller cannot
    /// disable it by naming a fab it does not belong to. Also excludes
    /// Disabled rows, matching <see cref="GetByClientIdAsync"/>.
    /// </summary>
    Task<Option<RegisteredClient>> GetWithinFabAsync(
        FabIdentifier fab, ClientId clientId, CancellationToken cancellationToken);

    /// <summary>Spec 454: the committed version, read without tracking; <c>None</c> when the client is gone.</summary>
    Task<Option<AggregateVersion>> GetVersionAsync(
        RegisteredClientIdentifier identifier, CancellationToken cancellationToken);

    /// <summary>The highest version any disabled client of this id reached, for the one that takes the id next.</summary>
    Task<Option<AggregateVersion>> FindReleasedVersionAsync(
        FabIdentifier fab, ClientId clientId, CancellationToken cancellationToken);

    void Add(RegisteredClient client);

    Task SaveAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The client ids of every row not disabled, of any kind (spec 320 plan
    /// §3) — what <c>OrphanedClientSweep</c> subtracts a stamped Keycloak
    /// client's id from to decide whether it has a row.
    /// </summary>
    Task<IReadOnlySet<ClientId>> GetActiveClientIdsAsync(CancellationToken cancellationToken);
}
