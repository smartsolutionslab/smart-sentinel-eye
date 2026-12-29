using SmartSentinelEye.EventIngestion.Application.Retention;
using SmartSentinelEye.EventIngestion.Infrastructure.Persistence;
using SmartSentinelEye.Shared.Contracts.EventIngestion;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Retention;

public sealed class PostgresEventMonthInventory(
    EventIngestionDbContext context,
    IEventBus events,
    ITransactionalCommit transactionalCommit) : IEventMonthInventory
{
    public Task<IReadOnlyList<EventMonth>> ListAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<EventMonth>>([]);

    public async Task<EventMonthRemoval> RemoveAsync(
        EventMonth month,
        Option<EventMonthArchivedV1> announcement,
        CancellationToken cancellationToken)
    {
        if (announcement.HasValue && context.ChangeTracker.HasChanges())
        {
            await events.PublishAsync(announcement.Value, cancellationToken);
            await transactionalCommit.CommitAsync(cancellationToken);
        }

        return EventMonthRemoval.Removed;
    }
}
