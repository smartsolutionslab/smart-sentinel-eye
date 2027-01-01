using System.Globalization;
using SmartSentinelEye.AuditObservability.Application.Retention;

namespace SmartSentinelEye.AuditObservability.Application.Tests.TestData;

/// <summary>Chunks on either side of the 90-day retention, as seen from <see cref="Now"/>.</summary>
internal static class RetentionChunks
{
    public static readonly DateTimeOffset Now =
        DateTimeOffset.Parse("2026-05-29T02:00:00Z", CultureInfo.InvariantCulture);

    public static AuditChunk Stale(int daysOld = 91) => EndedDaysAgo(daysOld);

    public static AuditChunk Fresh(int daysOld = 30) => EndedDaysAgo(daysOld);

    private static AuditChunk EndedDaysAgo(int daysOld) =>
        new(
            ChunkIdentifier: Guid.CreateVersion7(),
            OccurredFrom: Now.AddDays(-daysOld - 30),
            OccurredUntil: Now.AddDays(-daysOld));
}
