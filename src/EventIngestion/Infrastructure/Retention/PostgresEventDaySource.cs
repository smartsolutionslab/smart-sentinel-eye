using SmartSentinelEye.EventIngestion.Application.Retention;
using SmartSentinelEye.EventIngestion.Infrastructure.Persistence;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Retention;

public sealed class PostgresEventDaySource(EventIngestionDbContext context) : IEventDaySource
{
    public Task<long> CountAsync(EventDay day, CancellationToken cancellationToken) =>
        Task.FromResult((long)context.ChangeTracker.Entries().Count());

    public IAsyncEnumerable<ArchivedEvent> ReadAsync(EventDay day, CancellationToken cancellationToken) =>
        AsyncEnumerable.Empty<ArchivedEvent>();
}
