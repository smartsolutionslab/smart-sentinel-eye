using Microsoft.Extensions.DependencyInjection;

namespace SmartSentinelEye.Architecture.Tests.Persistence;

/// <summary>
/// Every context's <c>DbContext</c> resolves EF Core's non-retrying execution strategy. Wolverine's outbox uses
/// user-initiated transactions (ADR-0088), which the retrying strategy Aspire's component switches on by default
/// refuses outright.
/// </summary>
public class ExecutionStrategyCharacterisationTests
{
    private const string NonRetryingStrategyTypeName =
        "Microsoft.EntityFrameworkCore.Storage.NonRetryingExecutionStrategy";

    [Theory]
    [MemberData(nameof(PostgresComposition.AllContexts), MemberType = typeof(PostgresComposition))]
    public void The_created_db_context_resolves_the_non_retrying_execution_strategy(string contextName)
    {
        using var provider = PostgresComposition.Compose(contextName);
        using var scope = provider.CreateScope();
        using var dbContext = PostgresComposition.ResolveDbContext(contextName, scope.ServiceProvider);

        dbContext.Database.CreateExecutionStrategy().GetType().FullName.ShouldBe(
            NonRetryingStrategyTypeName,
            $"{contextName}'s DbContext must resolve the non-retrying execution strategy. "
            + "The retrying strategy (NpgsqlRetryingExecutionStrategy) refuses Wolverine's "
            + "user-initiated EF transactions (ADR-0088, UseEntityFrameworkCoreTransactions) and "
            + "changes the exception shape OutboxBacklogHealthCheck handles (ADR-0154 §Context). "
            + "Aspire's EnrichNpgsqlDbContext enables it by default via EnableRetryOnFailure unless "
            + "DisableRetry is set, which is why this must stay true.");
    }
}
