using Microsoft.EntityFrameworkCore;

namespace SmartSentinelEye.ServiceDefaults;

/// <summary>
/// Wolverine middleware that keeps the connection open until the message is settled. A handler commits through
/// its repository, and EF closes the connection with that commit. Wolverine then marks the inbox row as handled
/// on the same connection, which would fail and dead-letter a message that was carried out.
/// </summary>
public static class DurableInboxConnection<TDbContext>
    where TDbContext : DbContext
{
    public static Task BeforeAsync(TDbContext dbContext, CancellationToken cancellationToken) =>
        dbContext.Database.OpenConnectionAsync(cancellationToken);
}
