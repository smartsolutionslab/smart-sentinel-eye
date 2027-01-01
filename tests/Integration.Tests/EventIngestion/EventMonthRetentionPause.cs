using Microsoft.Extensions.Logging.Abstractions;
using SmartSentinelEye.EventIngestion.Infrastructure.Persistence;
using SmartSentinelEye.EventIngestion.Infrastructure.Retention;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.EventIngestion;

/// <summary>
/// Holds the retention lock, so that the service of the shared stack does not archive and remove
/// the old months a test has just created.
/// </summary>
internal sealed class EventMonthRetentionPause : IAsyncDisposable
{
    private readonly EventIngestionDbContext context;
    private readonly IAsyncDisposable held;

    private EventMonthRetentionPause(EventIngestionDbContext context, IAsyncDisposable held)
    {
        this.context = context;
        this.held = held;
    }

    public static async Task<EventMonthRetentionPause> StartAsync(AspireFixture aspire)
    {
        var context = await aspire.CreateEventIngestionDbContextAsync();
        PostgresEventRetentionLock retentionLock = new(context, NullLogger<PostgresEventRetentionLock>.Instance);
        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(30);
        while (DateTimeOffset.UtcNow < deadline)
        {
            var taken = await retentionLock.TryTakeAsync(CancellationToken.None);
            if (taken.HasValue)
            {
                return new EventMonthRetentionPause(context, taken.Value);
            }

            await Task.Delay(100);
        }

        await context.DisposeAsync();
        throw new TimeoutException("the retention lock did not become free within 30 seconds");
    }

    public async ValueTask DisposeAsync()
    {
        await held.DisposeAsync();
        await context.DisposeAsync();
    }
}
