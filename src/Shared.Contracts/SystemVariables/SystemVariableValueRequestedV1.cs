namespace SmartSentinelEye.Shared.Contracts.SystemVariables;

/// <summary>
/// Integration event raised by Automation requesting SystemVariables to set
/// <paramref name="Name"/> to <paramref name="Value"/>.
///
/// <para>
/// <paramref name="CausingEventIdentifier"/> is the <c>FabEventIngestedV1.EventIdentifier</c>
/// that triggered the rule, so the audit log can correlate cause and effect.
/// </para>
///
/// <para>
/// <paramref name="Rule"/> is the rule whose action produced the request. The consumer dedups on the
/// rule and the causing event together, so two rules setting one variable from one event both apply.
/// A message from an older publisher carries none.
/// </para>
/// </summary>
public sealed record SystemVariableValueRequestedV1(
    string Name,
    string Value,
    DateTimeOffset RequestedAt,
    Guid CausingEventIdentifier,
    EventMetadata Metadata,
    Guid? Rule = null) : IIntegrationEvent;
