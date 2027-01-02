using SmartSentinelEye.OverlayDesigner.Application.Queries;
using SmartSentinelEye.OverlayDesigner.Domain.Overlay;
using SmartSentinelEye.Tests.Common.EntityFramework;

namespace SmartSentinelEye.OverlayDesigner.Application.Tests.Fakes;

/// <summary>
/// In-memory IOverlayQuerySource for query-handler tests. Wraps the
/// repository's internal list in an AsyncQuery so EF Core's
/// ToListAsync / SingleOrDefaultAsync extensions resolve against an
/// IAsyncQueryProvider (mirrors the LayoutComposition + StreamDistribution
/// pattern).
/// </summary>
public sealed class InMemoryOverlayQuerySource(InMemoryOverlayRepository repository) : IOverlayQuerySource
{
    public IQueryable<Overlay> Overlays =>
        AsyncQuery.Over(repository.Overlays);
}
