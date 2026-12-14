using Microsoft.EntityFrameworkCore;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.SystemVariables.Application.EventHandlers;
using SmartSentinelEye.SystemVariables.Domain.Variable;

namespace SmartSentinelEye.SystemVariables.Infrastructure.Persistence;

/// <summary>
/// Postgres-backed dedup store for
/// <see cref="SystemVariableValueRequestedV1Handler"/>. Uses an
/// <c>INSERT ... ON CONFLICT DO NOTHING</c> on the
/// <c>variable_value_request_dedup</c> table; the unique row is
/// keyed on <c>(fab, variable_name, rule_identifier, causing_event_identifier)</c>.
/// <see cref="VariableValueRequestDedupSweepHostedService"/> ages rows out by <c>seen_at</c>.
/// </summary>
public sealed class VariableValueRequestDedupStore(
    SystemVariablesDbContext dbContext) : IVariableValueRequestDedupStore
{
    // The column's default, so an INSERT that omits the rule writes the same key.
    private static readonly Guid NoRule = Guid.Empty;

    public Task<bool> TryReserveAsync(
        FabIdentifier fab, string variableName, Guid causingEventIdentifier, CancellationToken cancellationToken) =>
        ReserveAsync(fab, variableName, NoRule, causingEventIdentifier, cancellationToken);

    public Task<bool> TryReserveAsync(
        FabIdentifier fab, string variableName, Guid rule, Guid causingEventIdentifier, CancellationToken cancellationToken) =>
        ReserveAsync(fab, variableName, rule, causingEventIdentifier, cancellationToken);

    private async Task<bool> ReserveAsync(
        FabIdentifier fab, string variableName, Guid rule, Guid causingEventIdentifier, CancellationToken cancellationToken)
    {
        Ensure.That(fab).IsNotNull();
        Ensure.That(variableName).IsNotNull().IsNotNullOrWhiteSpace();
        const string sql =
            """
            INSERT INTO variable_value_request_dedup (fab, variable_name, rule_identifier, causing_event_identifier, seen_at)
            VALUES ({0}, {1}, {2}, {3}, NOW())
            ON CONFLICT (fab, variable_name, rule_identifier, causing_event_identifier) DO NOTHING;
            """;
        var rowsAffected = await dbContext.Database
            .ExecuteSqlRawAsync(sql, [fab.Value, variableName, rule, causingEventIdentifier], cancellationToken);
        return rowsAffected == 1;
    }
}
