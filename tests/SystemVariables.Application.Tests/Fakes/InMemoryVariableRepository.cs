using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.Shared.Kernel.Primitives;
using SmartSentinelEye.SystemVariables.Domain.Variable;

namespace SmartSentinelEye.SystemVariables.Application.Tests.Fakes;

public sealed class InMemoryVariableRepository : IVariableRepository
{
    private readonly List<Variable> variables = [];

    public IReadOnlyList<Variable> Variables => variables;

    public List<VariableName> NameLookups { get; } = [];

    public Task<Option<Variable>> GetByIdentifierAsync(VariableIdentifier variable, CancellationToken cancellationToken)
    {
        var found = variables.SingleOrDefault(v => v.Id == variable);
        return Task.FromResult(found is null ? Option<Variable>.None : Option<Variable>.Some(found));
    }

    public Task<Option<Variable>> GetByNameAsync(FabIdentifier fab, VariableName name, CancellationToken cancellationToken)
    {
        Ensure.That(fab).IsNotNull();
        Ensure.That(name).IsNotNull();
        NameLookups.Add(name);
        // Archived names are released for re-use; only return non-Archived rows.
        // Fab is part of the match, not a filter applied afterwards: keyed on
        // the name alone this SingleOrDefault would throw the moment two fabs
        // use one name, which is the whole point of the feature.
        var found = variables.SingleOrDefault(v =>
            v.Fab == fab && v.Name == name && v.State != VariableState.Archived);
        return Task.FromResult(found is null ? Option<Variable>.None : Option<Variable>.Some(found));
    }

    public Task<bool> ExistsIncludingArchivedAsync(FabIdentifier fab, VariableName name, CancellationToken cancellationToken)
    {
        Ensure.That(fab).IsNotNull();
        Ensure.That(name).IsNotNull();
        var exists = variables.Any(variable => variable.Fab == fab && variable.Name == name);
        return Task.FromResult(exists);
    }

    public Task<Option<AggregateVersion>> FindReleasedVersionAsync(
        FabIdentifier fab, VariableName name, CancellationToken cancellationToken)
    {
        var last = variables
            .Where(variable => variable.Fab == fab && variable.Name == name && variable.State == VariableState.Archived)
            .MaxBy(variable => variable.Version.Value);
        return Task.FromResult(last is null
            ? Option<AggregateVersion>.None
            : Option<AggregateVersion>.Some(last.Version));
    }

    public void Add(Variable variable)
    {
        Ensure.That(variable).IsNotNull();
        variables.Add(variable);
    }

    /// <summary>
    /// Invoked for each pending domain event as it is saved, mirroring what
    /// <c>VariableRepository.SaveAsync</c> does through the dispatcher. Null —
    /// the default — drops them, which is what every case that only cares about
    /// aggregate state wants. A case that follows a value from an Automation
    /// request through to the overlay push needs the rest of the chain to run,
    /// and this is where production runs it.
    /// </summary>
    public Func<IDomainEvent, CancellationToken, Task>? OnDomainEvent { get; set; }

    public int SaveCallCount { get; private set; }

    public async Task SaveAsync(CancellationToken cancellationToken)
    {
        SaveCallCount++;
        foreach (var v in variables)
        {
            if (OnDomainEvent is { } handle)
            {
                foreach (var pending in v.PendingEvents.ToArray())
                {
                    await handle(pending, cancellationToken);
                }
            }

            v.ClearPendingEvents();
        }
    }
}
