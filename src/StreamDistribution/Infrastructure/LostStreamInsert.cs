using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace SmartSentinelEye.StreamDistribution.Infrastructure;

/// <summary>
/// ADR-0208: the registration inserted the camera's stream first. The lost insert wrote nothing, so a retry loads that
/// row. Matched on the SQLSTATE and table, because every failed save is a <see cref="DbUpdateException"/>.
/// </summary>
internal static class LostStreamInsert
{
    public static bool Matches(DbUpdateException exception) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, TableName: "streams" };
}
