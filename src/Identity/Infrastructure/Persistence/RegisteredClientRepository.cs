using Microsoft.EntityFrameworkCore;
using SmartSentinelEye.Identity.Domain.RegisteredClient;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.Shared.Kernel.Primitives;
using RegisteredClientAggregate = SmartSentinelEye.Identity.Domain.RegisteredClient.RegisteredClient;

namespace SmartSentinelEye.Identity.Infrastructure.Persistence;

public sealed class RegisteredClientRepository(
    IdentityDbContext dbContext,
    ITransactionalCommit commit,
    IDomainEventDispatcher domainEventDispatcher) : IRegisteredClientRepository
{
    public async Task<Option<RegisteredClientAggregate>> GetByIdentifierAsync(
        RegisteredClientIdentifier identifier, CancellationToken cancellationToken)
    {
        var found = await dbContext.RegisteredClients
            .FirstOrDefaultAsync(client => client.Id == identifier, cancellationToken);
        return found is null
            ? Option<RegisteredClientAggregate>.None
            : Option<RegisteredClientAggregate>.Some(found);
    }

    public async Task<Option<AggregateVersion>> GetVersionAsync(
        RegisteredClientIdentifier identifier, CancellationToken cancellationToken)
    {
        // No tracking: the replay compares against what is committed now, and a
        // tracked entity already loaded in this scope would answer with its stale version.
        var found = await dbContext.RegisteredClients
            .AsNoTracking()
            .Where(client => client.Id == identifier)
            .Select(client => client.Version)
            .FirstOrDefaultAsync(cancellationToken);
        return found is null
            ? Option<AggregateVersion>.None
            : Option<AggregateVersion>.Some(found);
    }

    public async Task<Option<RegisteredClientAggregate>> GetByClientIdAsync(
        ClientId clientId, CancellationToken cancellationToken)
    {
        Ensure.That(clientId).IsNotNull();
        // Disabled rows release the clientId for re-registration
        // (mirrors spec 005's archived-name pattern).
        var found = await dbContext.RegisteredClients
            .Where(client => client.ClientId == clientId)
            .Where(client => client.DisabledAt == null)
            .FirstOrDefaultAsync(cancellationToken);
        return found is null
            ? Option<RegisteredClientAggregate>.None
            : Option<RegisteredClientAggregate>.Some(found);
    }

    public async Task<Option<RegisteredClientAggregate>> GetWithinFabAsync(
        FabIdentifier fab, ClientId clientId, CancellationToken cancellationToken)
    {
        Ensure.That(clientId).IsNotNull();
        Ensure.That(fab).IsNotNull();

        // The fab is part of the predicate, not a check afterwards: another
        // fab's client is never materialised, so it cannot be leaked by a
        // caller that forgets to compare (mirrors CameraRepository.GetWithinFabAsync,
        // spec 180 US1). Disabled rows are excluded, matching GetByClientIdAsync.
        var found = await dbContext.RegisteredClients
            .Where(client => client.ClientId == clientId)
            .Where(client => client.Fab == fab)
            .Where(client => client.DisabledAt == null)
            .FirstOrDefaultAsync(cancellationToken);
        return found is null
            ? Option<RegisteredClientAggregate>.None
            : Option<RegisteredClientAggregate>.Some(found);
    }

    public async Task<Option<AggregateVersion>> FindReleasedVersionAsync(
        FabIdentifier fab, ClientId clientId, CancellationToken cancellationToken)
    {
        Ensure.That(fab).IsNotNull();
        Ensure.That(clientId).IsNotNull();
        var versions = await dbContext.RegisteredClients
            .Where(client => client.ClientId == clientId)
            .Where(client => client.Fab == fab)
            .Where(client => client.DisabledAt != null)
            .Select(client => client.Version)
            .ToListAsync(cancellationToken);
        return versions.Count == 0
            ? Option<AggregateVersion>.None
            : Option<AggregateVersion>.Some(versions.MaxBy(version => version.Value)!);
    }

    public void Add(RegisteredClientAggregate client)
    {
        Ensure.That(client).IsNotNull();
        dbContext.RegisteredClients.Add(client);
    }

    public async Task SaveAsync(CancellationToken cancellationToken)
    {
        var tracked = dbContext.ChangeTracker
            .Entries<RegisteredClientAggregate>()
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
        foreach (var client in tracked)
        {
            var events = client.PendingEvents.ToArray();
            client.ClearPendingEvents();
            await domainEventDispatcher.DispatchAsync(events, cancellationToken);
        }

        await commit.CommitAsync(cancellationToken);
    }

    // Spec 320 (#2181) plan §3 — mirrors GetByClientIdAsync's DisabledAt
    // filter, of any kind.
    public async Task<IReadOnlySet<ClientId>> GetActiveClientIdsAsync(CancellationToken cancellationToken)
    {
        var active = await dbContext.RegisteredClients
            .AsNoTracking()
            .Where(client => client.DisabledAt == null)
            .Select(client => client.ClientId)
            .ToListAsync(cancellationToken);
        return active.ToHashSet();
    }
}
