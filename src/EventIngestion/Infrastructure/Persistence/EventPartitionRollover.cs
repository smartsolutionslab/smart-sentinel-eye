using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Persistence;

public sealed class EventPartitionRollover(
    IDbContextFactory<EventIngestionDbContext> contexts,
    ILogger<EventPartitionRollover> logger)
{
    public Task RollAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        _ = (contexts, logger, now, cancellationToken);
        throw new NotImplementedException();
    }

    public static IReadOnlyList<string> BuildMonthlyPartitionDdl(string fabPartition, DateTimeOffset now)
        => throw new NotImplementedException();
}
