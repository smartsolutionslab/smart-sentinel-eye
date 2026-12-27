using Microsoft.EntityFrameworkCore;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.EventIngestion.Domain.WebhookIntegration;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Persistence;

public sealed class WebhookIntegrationRepository(
    EventIngestionDbContext dbContext,
    ITransactionalCommit commit,
    IDomainEventDispatcher domainEventDispatcher) : IWebhookIntegrationRepository
{
    public async Task<Option<WebhookIntegration>> GetByNameAsync(
        WebhookIntegrationName name, CancellationToken cancellationToken)
    {
        Ensure.That(name).IsNotNull();
        var found = await dbContext.WebhookIntegrations
            .Where(integration => integration.Name == name)
            .OrderByDescending(integration => integration.RevokedAt == null)
            .ThenByDescending(integration => integration.RegisteredAt)
            .FirstOrDefaultAsync(cancellationToken);
        return found is null ? Option<WebhookIntegration>.None : Option<WebhookIntegration>.Some(found);
    }

    public async Task<Option<WebhookIntegration>> GetWithinFabAsync(
        FabIdentifier fab, WebhookIntegrationName name, CancellationToken cancellationToken)
    {
        Ensure.That(fab).IsNotNull();
        Ensure.That(name).IsNotNull();

        // The fab is part of the predicate, not a check afterwards: an
        // integration registered in another fab is never materialised, so it
        // cannot be mutated by a caller that forgets to compare (mirrors
        // RegisteredClientRepository.GetWithinFabAsync, spec 180).
        var found = await dbContext.WebhookIntegrations
            .Where(integration => integration.Name == name)
            .Where(integration => integration.Fab == fab)
            .OrderByDescending(integration => integration.RevokedAt == null)
            .ThenByDescending(integration => integration.RegisteredAt)
            .FirstOrDefaultAsync(cancellationToken);
        return found is null ? Option<WebhookIntegration>.None : Option<WebhookIntegration>.Some(found);
    }

    public async Task<bool> IsRevokedByKeycloakClientIdAsync(
        KeycloakClientIdentifier keycloakClientId, CancellationToken cancellationToken)
    {
        Ensure.That(keycloakClientId).IsNotNull();

        return await dbContext.WebhookIntegrations
            .AnyAsync(
                integration => integration.KeycloakClientId == keycloakClientId
                    && integration.RevokedAt != null
                    && !dbContext.WebhookIntegrations.Any(live =>
                        live.Name == integration.Name
                        && live.KeycloakClientId == keycloakClientId
                        && live.RevokedAt == null),
                cancellationToken);
    }

    public void Add(WebhookIntegration integration)
    {
        Ensure.That(integration).IsNotNull();
        dbContext.WebhookIntegrations.Add(integration);
    }

    public async Task SaveAsync(CancellationToken cancellationToken)
    {
        var tracked = dbContext.ChangeTracker
            .Entries<WebhookIntegration>()
            .Where(entry => entry.Entity.PendingEvents.Count > 0)
            .Select(entry => entry.Entity)
            .ToArray();

        // Dispatch first: the announcement is captured into the outbox, and the
        // commit below writes the rows and the messages in one transaction
        // (spec 021 FR-001). It used to be the other way round, and the gap
        // between the two was where an integration event went missing.
        //
        // Which means a handler now runs before the write is durable, and one
        // that throws fails the write rather than leaving the row behind. Every
        // handler on this path publishes and does nothing else - checked across
        // all twelve (research.md R2), not assumed.
        foreach (var integration in tracked)
        {
            var events = integration.PendingEvents.ToArray();
            integration.ClearPendingEvents();
            await domainEventDispatcher.DispatchAsync(events, cancellationToken);
        }

        await commit.CommitAsync(cancellationToken);
    }
}
