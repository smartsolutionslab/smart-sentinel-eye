using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Logging;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.SystemVariables.Domain.Variable;

namespace SmartSentinelEye.SystemVariables.Application;

[ExcludeFromCodeCoverage]
internal static partial class Log
{
    [LoggerMessage(Level = LogLevel.Information, Message = "Set variable {Variable} '{Name}' = '{Value}' by {Operator}.")]
    public static partial void SetVariable(this ILogger logger, VariableIdentifier variable, VariableName name, string value, OperatorIdentifier @operator);

    [LoggerMessage(Level = LogLevel.Information, Message = "Defined variable {Variable} '{Name}' ({Type}) by {Operator}.")]
    public static partial void DefinedVariable(this ILogger logger, VariableIdentifier variable, VariableName name, VariableType type, OperatorIdentifier @operator);

    [LoggerMessage(Level = LogLevel.Information, Message = "Archived variable {Variable} '{Name}' by {Operator}.")]
    public static partial void ArchivedVariable(this ILogger logger, VariableIdentifier variable, VariableName name, OperatorIdentifier @operator);

    [LoggerMessage(Level = LogLevel.Debug, Message = "No overlays reference variable '{Name}'; skipping push fan-out.")]
    public static partial void NoOverlaysReferenceVariable(this ILogger logger, VariableName name);

    [LoggerMessage(Level = LogLevel.Information, Message = "Pushed ResolvedOverlayTextChanged to {Count} overlays after '{Name}' changed.")]
    public static partial void PushedResolvedTextAfterChange(this ILogger logger, int count, VariableName name);

    [LoggerMessage(Level = LogLevel.Information, Message = "Pushed ResolvedOverlayTextChanged to {Count} overlays after '{Name}' was archived.")]
    public static partial void PushedResolvedTextAfterArchive(this ILogger logger, int count, VariableName name);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Reverse-index dropped overlay {Overlay} after archive.")]
    public static partial void ReverseIndexDroppedOverlay(this ILogger logger, Guid overlay);

    [LoggerMessage(Level = LogLevel.Information, Message = "Reverse-index kept overlay {Overlay}: the archive of revision {Revision} ends publication {Publication}, and a later one is held.")]
    public static partial void ReverseIndexKeptOverlay(this ILogger logger, Guid overlay, int revision, int? publication);

    [LoggerMessage(Level = LogLevel.Information, Message = "Reverse-index ignored the publish of overlay {Overlay} v{Revision}: publication {Publication} has ended or a later one was seen.")]
    public static partial void ReverseIndexIgnoredPublish(this ILogger logger, Guid overlay, int revision, int? publication);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Reverse-index upserted for overlay {Overlay} v{Revision}; {LabelCount} label(s).")]
    public static partial void ReverseIndexUpserted(this ILogger logger, Guid overlay, int revision, int labelCount);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Dedup hit for variable '{Name}' in fab '{Fab}' caused by {CausingEvent}; no-op.")]
    public static partial void DedupHit(this ILogger logger, FabIdentifier fab, string name, Guid causingEvent);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Value request for '{Name}' carries no fab; dropping (caused by {CausingEvent}).")]
    public static partial void ValueRequestWithoutFab(this ILogger logger, string name, Guid causingEvent);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Value request for '{Name}' carries unusable fab '{Fab}'; dropping (caused by {CausingEvent}).")]
    public static partial void ValueRequestWithUnusableFab(this ILogger logger, Exception exception, string fab, string name, Guid causingEvent);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Variable '{Name}' is not defined in fab '{Fab}'; value change dropped (caused by {CausingEvent}).")]
    public static partial void VariableNotInFab(this ILogger logger, FabIdentifier fab, string name, Guid causingEvent);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Invalid variable name '{Name}' in V1; dropping (caused by {CausingEvent}).")]
    public static partial void InvalidVariableName(this ILogger logger, Exception exception, string name, Guid causingEvent);

    [LoggerMessage(Level = LogLevel.Warning, Message = "SetVariableValue failed for '{Name}' = '{Value}' (caused by {CausingEvent}): {Code}.")]
    public static partial void SetVariableValueFailed(this ILogger logger, string name, string value, Guid causingEvent, string code);
}
