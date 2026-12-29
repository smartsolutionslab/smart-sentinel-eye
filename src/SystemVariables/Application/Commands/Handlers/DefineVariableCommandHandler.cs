using Microsoft.Extensions.Logging;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.SystemVariables.Domain.Variable;

namespace SmartSentinelEye.SystemVariables.Application.Commands.Handlers;

public sealed class DefineVariableCommandHandler(IVariableRepository variables, IClock clock, ILogger<DefineVariableCommandHandler> logger)
    : ICommandHandler<DefineVariableCommand, Result<VariableIdentifier, DefineVariableError>>
{
    public async Task<Result<VariableIdentifier, DefineVariableError>> HandleAsync(DefineVariableCommand command, CancellationToken cancellationToken)
    {
        Ensure.That(command).IsNotNull();

        (var fab, var name, var type, var initialValue, var booleanLabels, var definedBy) = command;

        // Name uniqueness within the fab (FR-001 / FR-005). Archived names are
        // free, and another fab holding the name is not a collision at all.
        var existing = await variables.GetByNameAsync(fab, name, cancellationToken);
        if (existing.HasValue)
        {
            return Failure(DefineVariableFailures.VariableNameTaken(fab.Value, name.Value));
        }

        // BooleanLabels presence rules. The domain aggregate enforces
        // these too; mapping to typed ApiError happens here so the
        // HTTP layer gets a 400 instead of a 500.
        if (type == VariableType.Boolean && booleanLabels is null)
        {
            return Failure(DefineVariableFailures.BooleanLabelsRequired());
        }
        if (type != VariableType.Boolean && booleanLabels is not null)
        {
            return Failure(DefineVariableFailures.BooleanLabelsOnlyOnBoolean());
        }

        Variable variable;
        try
        {
            variable = Variable.Define(fab, name, type, initialValue, booleanLabels, definedBy, clock);
        }
        catch (ArgumentException)
        {
            // The domain aggregate raised on initial-value-vs-type
            // mismatch; remap to a typed ApiError.
            return Failure(DefineVariableFailures.InitialValueTypeMismatch(type.Value));
        }

        var released = await variables.FindReleasedVersionAsync(fab, name, cancellationToken);
        if (released.HasValue)
        {
            variable.ContinueAfter(released.Value);
        }

        variables.Add(variable);
        await variables.SaveAsync(cancellationToken);

        logger.DefinedVariable(variable.Id, name, type, definedBy);

        return Success(variable.Id);
    }
}
