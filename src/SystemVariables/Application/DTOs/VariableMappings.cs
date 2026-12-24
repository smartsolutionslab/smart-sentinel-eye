using System.Globalization;
using SmartSentinelEye.SystemVariables.Domain.Variable;

namespace SmartSentinelEye.SystemVariables.Application.DTOs;

internal static class VariableMappings
{
    public static VariableDto ToDto(this Variable variable) =>
        new(
            VariableIdentifier: variable.Id.Value,
            Version: variable.Version,
            Fab: variable.Fab.Value,
            Name: variable.Name.Value,
            Type: variable.Type.Value,
            State: variable.State.Value,
            Value: ToDisplayedValue(variable.Value),
            TruthyLabel: variable.BooleanLabels?.TruthyLabel,
            FalsyLabel: variable.BooleanLabels?.FalsyLabel,
            CreatedAt: variable.Creation.At,
            CreatedBy: variable.Creation.By.Value);

    // The wire form of a number is G17, which shows an entered 23.4 as 23.399999999999999.
    private static string? ToDisplayedValue(VariableValue value) => value switch
    {
        VariableValue.Unset => null,
        VariableValue.NumberValue number => number.Value.ToString(CultureInfo.InvariantCulture),
        _ => value.ToWireString(),
    };
}
