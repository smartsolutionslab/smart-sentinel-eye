using Microsoft.EntityFrameworkCore;
using SmartSentinelEye.Integration.Tests.Fixtures;
using SmartSentinelEye.ServiceDefaults.Persistence;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.SystemVariables.Domain.Variable;
using SmartSentinelEye.SystemVariables.Infrastructure.Persistence;

namespace SmartSentinelEye.Integration.Tests.SystemVariables;

// EF writes no row for a value that did not change, so the concurrency token alone does not guard it.
[Collection(AspireCollection.Name)]
public sealed class UnchangedVariableValueRaceIntegrationTests(AspireFixture aspire)
{
    private static readonly OperatorIdentifier Operator = OperatorIdentifier.From(Guid.CreateVersion7());
    private static readonly VariableValue Five = new VariableValue.NumberValue(5);
    private static readonly VariableValue Seven = new VariableValue.NumberValue(7);

    [Theory]
    [InlineData(5)]
    [InlineData(6)]
    public async Task Setting_a_value_loses_to_a_change_since_it_was_read_even_when_it_changes_nothing(double value)
    {
        var variable = await DefineAsync();
        await using var late = await VersionedContextAsync();
        var readBeforeTheChange = await LoadAsync(late, variable);
        await SetAsync(variable, Seven);

        readBeforeTheChange.SetValue(new VariableValue.NumberValue(value), Operator, new SystemClock(), Option<DateTimeOffset>.None);

        await Should.ThrowAsync<DbUpdateConcurrencyException>(() => RepositoryOf(late).SaveAsync(CancellationToken.None));
        (await CommittedAsync(variable)).Value.ShouldBe(Seven);
    }

    [Fact]
    public async Task Setting_the_value_a_variable_has_still_succeeds_and_leaves_its_version()
    {
        var variable = await DefineAsync();
        var before = await CommittedAsync(variable);

        await SetAsync(variable, Five);

        (await CommittedAsync(variable)).Version.ShouldBe(before.Version, "an operator's open edit is not stale for a value that did not move");
    }

    private async Task<VariableIdentifier> DefineAsync()
    {
        await using var context = await VersionedContextAsync();
        var variable = Variable.Define(
            FabIdentifier.From("munich"),
            VariableName.From($"race_{Guid.CreateVersion7():N}"),
            VariableType.Number,
            Five,
            booleanLabels: null,
            Operator,
            new SystemClock());
        var repository = RepositoryOf(context);
        repository.Add(variable);
        await repository.SaveAsync(CancellationToken.None);
        return variable.Id;
    }

    private async Task SetAsync(VariableIdentifier identifier, VariableValue value)
    {
        await using var context = await VersionedContextAsync();
        var variable = await LoadAsync(context, identifier);
        variable.SetValue(value, Operator, new SystemClock(), Option<DateTimeOffset>.None);
        await RepositoryOf(context).SaveAsync(CancellationToken.None);
    }

    private async Task<Variable> CommittedAsync(VariableIdentifier identifier)
    {
        await using var context = await VersionedContextAsync();
        return await LoadAsync(context, identifier);
    }

    private static async Task<Variable> LoadAsync(SystemVariablesDbContext context, VariableIdentifier identifier) =>
        (await RepositoryOf(context).GetByIdentifierAsync(identifier, CancellationToken.None)).Value;

    private static VariableRepository RepositoryOf(SystemVariablesDbContext context) =>
        new(context, new SaveChangesCommit(context), new NoOpDomainEventDispatcher());

    private async Task<SystemVariablesDbContext> VersionedContextAsync()
    {
        await using var provisioned = await aspire.CreateSystemVariablesDbContextAsync();
        var options = new DbContextOptionsBuilder<SystemVariablesDbContext>()
            .UseNpgsql(provisioned.Database.GetConnectionString())
            .AddInterceptors(new AggregateVersionInterceptor())
            .Options;
        return new SystemVariablesDbContext(options);
    }

    private sealed class SaveChangesCommit(SystemVariablesDbContext dbContext) : ITransactionalCommit
    {
        public async Task CommitAsync(CancellationToken cancellationToken)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            if (dbContext.Database.CurrentTransaction is { } transaction)
            {
                await transaction.CommitAsync(cancellationToken);
            }
        }
    }

    private sealed class NoOpDomainEventDispatcher : IDomainEventDispatcher
    {
        public Task DispatchAsync(IEnumerable<IDomainEvent> domainEvents, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
