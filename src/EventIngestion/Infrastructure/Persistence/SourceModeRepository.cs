using Microsoft.EntityFrameworkCore;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.EventIngestion.Domain.SourceMode;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.Shared.Kernel.Primitives;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Persistence;

public sealed class SourceModeRepository(
    EventIngestionDbContext dbContext,
    ITransactionalCommit commit,
    IDomainEventDispatcher domainEventDispatcher) : ISourceModeRepository
{
    public async Task<Option<SourceMode>> GetAsync(
        FabIdentifier fab, Source source, CancellationToken cancellationToken)
    {
        Ensure.That(fab).IsNotNull();
        Ensure.That(source).IsNotNull();

        var found = await dbContext.SourceModes
            .Where(sourceMode => sourceMode.Fab == fab && sourceMode.Source == source)
            .Where(sourceMode => sourceMode.UndeclaredAt == null)
            .FirstOrDefaultAsync(cancellationToken);

        return found is null ? Option<SourceMode>.None : Option<SourceMode>.Some(found);
    }

    public async Task<Option<AggregateVersion>> FindReleasedVersionAsync(
        FabIdentifier fab, Source source, CancellationToken cancellationToken)
    {
        Ensure.That(fab).IsNotNull();
        Ensure.That(source).IsNotNull();

        var versions = await dbContext.SourceModes
            .Where(sourceMode => sourceMode.Fab == fab && sourceMode.Source == source)
            .Where(sourceMode => sourceMode.UndeclaredAt != null)
            .Select(sourceMode => sourceMode.Version)
            .ToListAsync(cancellationToken);

        return versions.Count == 0
            ? Option<AggregateVersion>.None
            : Option<AggregateVersion>.Some(versions.MaxBy(version => version.Value)!);
    }

    public void Add(SourceMode sourceMode)
    {
        Ensure.That(sourceMode).IsNotNull();
        dbContext.SourceModes.Add(sourceMode);
    }

    public async Task SaveAsync(CancellationToken cancellationToken)
    {
        var tracked = dbContext.ChangeTracker
            .Entries<SourceMode>()
            .Where(entry => entry.Entity.PendingEvents.Count > 0)
            .Select(entry => entry.Entity)
            .ToArray();

        // Dispatch first, same as RegisteredEventTypeRepository: the outbox
        // capture and the row commit below happen in one transaction. Nothing
        // subscribes to either domain event this aggregate raises (FR-014),
        // so this loop dispatches to no handler.
        foreach (var sourceMode in tracked)
        {
            var events = sourceMode.PendingEvents.ToArray();
            sourceMode.ClearPendingEvents();
            await domainEventDispatcher.DispatchAsync(events, cancellationToken);
        }

        await commit.CommitAsync(cancellationToken);
    }
}
