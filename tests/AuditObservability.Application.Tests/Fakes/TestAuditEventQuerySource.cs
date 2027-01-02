using SmartSentinelEye.AuditObservability.Application.Queries;
using SmartSentinelEye.Tests.Common.EntityFramework;
using AuditEventEntity = SmartSentinelEye.AuditObservability.Domain.AuditEvent.AuditEvent;

namespace SmartSentinelEye.AuditObservability.Application.Tests.Fakes;

/// <summary>
/// In-memory <see cref="IAuditEventQuerySource"/> backed by
/// <see cref="AsyncQuery"/> so EF Core's async
/// extensions (<c>ToListAsync</c>, <c>FirstOrDefaultAsync</c>)
/// work without a real DbContext. Mirrors the
/// EventIngestion.Application.Tests pattern.
/// </summary>
internal sealed class TestAuditEventQuerySource(IEnumerable<AuditEventEntity> seed) : IAuditEventQuerySource
{
    public IQueryable<AuditEventEntity> AuditEvents { get; } =
        AsyncQuery.Over(seed);
}
