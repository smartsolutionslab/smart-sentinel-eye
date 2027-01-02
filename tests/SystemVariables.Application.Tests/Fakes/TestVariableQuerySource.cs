using SmartSentinelEye.SystemVariables.Application.Queries;
using SmartSentinelEye.SystemVariables.Domain.Variable;
using SmartSentinelEye.Tests.Common.EntityFramework;

namespace SmartSentinelEye.SystemVariables.Application.Tests.Fakes;

/// <summary>
/// In-memory <see cref="IVariableQuerySource"/> for query-handler tests:
/// wraps a <c>List&lt;Variable&gt;</c> in an async-enumerable queryable
/// so EF Core's async extensions (<c>SingleOrDefaultAsync</c>,
/// <c>ToListAsync</c>) work without a real DbContext.
/// </summary>
internal sealed class TestVariableQuerySource(IEnumerable<Variable> seed) : IVariableQuerySource
{
    public IQueryable<Variable> Variables { get; } =
        AsyncQuery.Over(seed);
}
