using SmartSentinelEye.StreamDistribution.Application.Queries;
using SmartSentinelEye.Tests.Common.EntityFramework;

namespace SmartSentinelEye.StreamDistribution.Application.Tests.Fakes;

/// <summary>
/// In-memory IStreamQuerySource for query-handler tests. Wraps the
/// repository's internal list in an AsyncQuery so EF Core's
/// CountAsync / ToListAsync / SingleOrDefaultAsync extensions resolve
/// against an IAsyncQueryProvider (same pattern as the CameraCatalog
/// tests, ADR-0052).
/// </summary>
public sealed class InMemoryStreamQuerySource(InMemoryStreamRepository repository) : IStreamQuerySource
{
    public IQueryable<Domain.Stream.Stream> Streams =>
        AsyncQuery.Over(repository.Streams);
}
