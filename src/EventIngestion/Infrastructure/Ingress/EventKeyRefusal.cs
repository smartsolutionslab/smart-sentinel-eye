using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartSentinelEye.EventIngestion.Infrastructure.Persistence.Configurations;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Ingress;

internal static class EventKeyRefusal
{
    // Only the event key's own constraint: any other unique violation is still a failure to retry.
    public static bool Is(Exception exception) => exception switch
    {
        PostgresException postgres => IsEventKeyViolation(postgres),
        DbUpdateException { InnerException: PostgresException inner } => IsEventKeyViolation(inner),
        _ => false,
    };

    private static bool IsEventKeyViolation(PostgresException exception) =>
        exception.SqlState == PostgresErrorCodes.UniqueViolation
        && exception.ConstraintName == EventKeyConfiguration.PrimaryKeyName;
}
