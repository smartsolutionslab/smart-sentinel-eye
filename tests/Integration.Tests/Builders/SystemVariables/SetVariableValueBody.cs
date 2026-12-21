namespace SmartSentinelEye.Integration.Tests.Builders.SystemVariables;

/// <summary>The wire shape of <c>PUT /system-variables/{name}/value</c>, member names as on the wire.</summary>
internal sealed record SetVariableValueBody(string Value);
