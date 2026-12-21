namespace SmartSentinelEye.Integration.Tests.Builders.SystemVariables;

/// <summary>The wire shape of <c>POST /system-variables</c>; the initial value and both labels are written, as json null when absent.</summary>
internal sealed record DefineVariableBody(
    string Name,
    string Type,
    string? InitialValue,
    string? TruthyLabel,
    string? FalsyLabel);
