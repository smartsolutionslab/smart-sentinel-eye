using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.EventIngestion.Domain.WebhookIntegration;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.Shared.Kernel.Tests;

namespace SmartSentinelEye.EventIngestion.Application.Tests.Fakes;

/// <summary>
/// Stands in for <c>WebhookIntegrationRepository</c> plus
/// <c>AggregateVersionInterceptor</c>. It reproduces the version bump
/// because omitting it left every Application-layer concurrency assertion
/// running at version 0 — which is also <c>default(int)</c>, so the gate was
/// only ever tested at the one value that cannot distinguish a real
/// comparison from no comparison.
/// </summary>
public sealed class InMemoryWebhookIntegrationRepository : IWebhookIntegrationRepository
{
    private readonly List<WebhookIntegration> integrations = [];
    private readonly HashSet<Guid> persisted = [];

    public IReadOnlyList<WebhookIntegration> Integrations => integrations;

    /// <summary>
    /// Places an integration that already exists in the database, at
    /// <paramref name="version"/>. Distinct from <see cref="Add"/>, which is
    /// the production path for a row being created now: the interceptor does
    /// not bump <c>Added</c> roots, so only a seeded row's next save moves.
    /// </summary>
    public void Seed(WebhookIntegration integration, int version = 0)
    {
        Ensure.That(integration).IsNotNull();

        AggregateVersions.SetTo(integration, version);

        integrations.Add(integration);
        persisted.Add(integration.Id.Value);
        integration.ClearPendingEvents();
    }

    public Task<Option<WebhookIntegration>> GetByNameAsync(
        WebhookIntegrationName name, CancellationToken cancellationToken)
    {
        Ensure.That(name).IsNotNull();
        var found = PreferLive(integrations.Where(i => i.Name == name));
        return Task.FromResult(found is null
            ? Option<WebhookIntegration>.None
            : Option<WebhookIntegration>.Some(found));
    }

    /// <summary>
    /// Spec 182 US2 (#2280). Mirrors the production predicate the fix adds:
    /// fab is part of the match, not a filter applied afterwards, so an
    /// integration registered in a different fab is never materialised for a
    /// rotation announcement that names another one.
    /// </summary>
    public Task<Option<WebhookIntegration>> GetWithinFabAsync(
        FabIdentifier fab, WebhookIntegrationName name, CancellationToken cancellationToken)
    {
        Ensure.That(fab).IsNotNull();
        Ensure.That(name).IsNotNull();
        var found = PreferLive(integrations.Where(i => i.Name == name && i.Fab == fab));
        return Task.FromResult(found is null
            ? Option<WebhookIntegration>.None
            : Option<WebhookIntegration>.Some(found));
    }

    /// <summary>
    /// Mirrors the production check: a revoked row sharing this client id makes
    /// the lookup true unless its name is live again under the same client.
    /// </summary>
    public Task<bool> IsRevokedByKeycloakClientIdAsync(
        KeycloakClientIdentifier keycloakClientId, CancellationToken cancellationToken)
    {
        Ensure.That(keycloakClientId).IsNotNull();
        var revoked = integrations.Any(
            i => i.KeycloakClientId == keycloakClientId && i.IsRevoked
                && !integrations.Any(live =>
                    live.Name == i.Name && live.KeycloakClientId == keycloakClientId && !live.IsRevoked));
        return Task.FromResult(revoked);
    }

    private static WebhookIntegration? PreferLive(IEnumerable<WebhookIntegration> named) =>
        named.OrderByDescending(i => !i.IsRevoked).ThenByDescending(i => i.RegisteredAt.Value).FirstOrDefault();

    public void Add(WebhookIntegration integration)
    {
        Ensure.That(integration).IsNotNull();
        integrations.Add(integration);
    }

    public int SaveCallCount { get; private set; }

    public Task SaveAsync(CancellationToken cancellationToken)
    {
        SaveCallCount++;
        foreach (var i in integrations)
        {
            // Mirrors AggregateVersionInterceptor.RequiresBump: an Added root
            // starts at 0 and is not bumped; an already-persisted root with
            // changes is. Pending events stand in for the change tracker's
            // Modified state — every mutator on this aggregate raises one.
            var wasAlreadyPersisted = !persisted.Add(i.Id.Value);
            if (wasAlreadyPersisted && i.PendingEvents.Count > 0)
            {
                AggregateVersions.Bump(i);
            }

            i.ClearPendingEvents();
        }

        return Task.CompletedTask;
    }
}
