using Microsoft.EntityFrameworkCore;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.Shared.Kernel.Primitives;
using SmartSentinelEye.SystemVariables.Domain.Variable;

namespace SmartSentinelEye.SystemVariables.Infrastructure.Persistence;

public sealed class VariableRepository(
    SystemVariablesDbContext dbContext,
    ITransactionalCommit commit,
    IDomainEventDispatcher domainEventDispatcher) : IVariableRepository
{
    public async Task<Option<Variable>> GetByIdentifierAsync(
        VariableIdentifier variable, CancellationToken cancellationToken)
    {
        var found = await dbContext.Variables
            .FirstOrDefaultAsync(candidate => candidate.Id == variable, cancellationToken);
        return found is null ? Option<Variable>.None : Option<Variable>.Some(found);
    }

    public async Task<Option<Variable>> GetByNameAsync(
        FabIdentifier fab, VariableName name, CancellationToken cancellationToken)
    {
        Ensure.That(fab).IsNotNull();
        Ensure.That(name).IsNotNull();
        // FR-005: archived names are released for re-use; only return non-Archived
        // rows. See IVariableRepository.GetByNameAsync — a command resolving by
        // name therefore treats an archived variable as not-found, not a conflict.
        var found = await dbContext.Variables
            .Where(variable => variable.Fab == fab)
            .Where(variable => variable.Name == name)
            .Where(variable => variable.State != VariableState.Archived)
            .FirstOrDefaultAsync(cancellationToken);
        return found is null ? Option<Variable>.None : Option<Variable>.Some(found);
    }

    public Task<bool> ExistsIncludingArchivedAsync(
        FabIdentifier fab, VariableName name, CancellationToken cancellationToken)
    {
        Ensure.That(fab).IsNotNull();
        Ensure.That(name).IsNotNull();
        return dbContext.Variables
            .Where(variable => variable.Fab == fab)
            .Where(variable => variable.Name == name)
            .AnyAsync(cancellationToken);
    }

    public async Task<Option<AggregateVersion>> FindReleasedVersionAsync(
        FabIdentifier fab, VariableName name, CancellationToken cancellationToken)
    {
        Ensure.That(fab).IsNotNull();
        Ensure.That(name).IsNotNull();
        var versions = await dbContext.Variables
            .Where(variable => variable.Fab == fab)
            .Where(variable => variable.Name == name)
            .Where(variable => variable.State == VariableState.Archived)
            .Select(variable => variable.Version)
            .ToListAsync(cancellationToken);
        return versions.Count == 0
            ? Option<AggregateVersion>.None
            : Option<AggregateVersion>.Some(versions.MaxBy(version => version.Value)!);
    }

    public void Add(Variable variable)
    {
        Ensure.That(variable).IsNotNull();
        dbContext.Variables.Add(variable);
    }

    public async Task SaveAsync(CancellationToken cancellationToken)
    {
        var tracked = dbContext.ChangeTracker
            .Entries<Variable>()
            .Where(entry => entry.Entity.PendingEvents.Count > 0)
            .Select(entry => entry.Entity)
            .ToArray();

        // A concurrent change to another variable of the same overlay must wait at the version row until
        // this one commits, or each resolves the other's old value. The commit below ends the transaction.
        await using var transaction = dbContext.Database.CurrentTransaction is null
            ? await dbContext.Database.BeginTransactionAsync(cancellationToken)
            : null;

        // Dispatch first, then commit the rows and the messages together (spec
        // 021 FR-001). The handler behind this one is the only one of the twelve
        // that reads as well as publishes, which is why this repository landed
        // on its own rather than among the seven identical ones.
        //
        // It is safe, and not by luck: the changed variable's value comes from
        // the domain event, not from a query, and the siblings it looks up are
        // not written by this transaction. Where a sibling ever were, the read
        // goes through the same DbContext and would see the pending change
        // rather than a stale one.
        foreach (var variable in tracked)
        {
            var events = variable.PendingEvents.ToArray();
            variable.ClearPendingEvents();
            await domainEventDispatcher.DispatchAsync(events, cancellationToken);
        }

        foreach (var variable in tracked.Where(variable => dbContext.Entry(variable).State == EntityState.Unchanged))
        {
            await RefuseIfChangedSinceLoadAsync(variable, cancellationToken);
        }

        await commit.CommitAsync(cancellationToken);
    }

    // EF writes no row for a value that stays the same, so nothing else would stop a stale one from being
    // announced. The update changes nothing: it holds the row until the commit.
    private async Task RefuseIfChangedSinceLoadAsync(Variable variable, CancellationToken cancellationToken)
    {
        var identifier = variable.Id;
        var loaded = variable.Version;

        var matched = await dbContext.Variables
            .Where(candidate => candidate.Id == identifier && candidate.Version == loaded)
            .ExecuteUpdateAsync(set => set.SetProperty(candidate => candidate.Version, candidate => candidate.Version), cancellationToken);

        if (matched == 0)
        {
            throw new DbUpdateConcurrencyException($"Variable {identifier} changed since it was read.");
        }
    }
}
