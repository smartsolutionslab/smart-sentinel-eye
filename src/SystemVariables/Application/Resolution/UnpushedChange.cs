using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.SystemVariables.Domain.Variable;

namespace SmartSentinelEye.SystemVariables.Application.Resolution;

/// <summary>A variable changed or archived before the index knew which overlays show it.</summary>
public sealed record UnpushedChange(
    FabIdentifier Fab,
    VariableName Variable,
    DateTimeOffset ChangedAt,
    OperatorIdentifier ChangedBy);
