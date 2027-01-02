using SmartSentinelEye.LayoutComposition.Application.Queries;
using SmartSentinelEye.Tests.Common.EntityFramework;

namespace SmartSentinelEye.LayoutComposition.Application.Tests.Fakes;

/// <summary>
/// In-memory ILayoutQuerySource for query-handler tests. Wraps the
/// repository's internal list in an AsyncQuery so EF Core's
/// ToListAsync / SingleOrDefaultAsync extensions resolve against an
/// IAsyncQueryProvider (mirrors the StreamDistribution pattern).
/// </summary>
public sealed class InMemoryLayoutQuerySource(InMemoryLayoutRepository repository) : ILayoutQuerySource
{
    public IQueryable<Layout> Layouts =>
        AsyncQuery.Over(repository.Layouts);
}
