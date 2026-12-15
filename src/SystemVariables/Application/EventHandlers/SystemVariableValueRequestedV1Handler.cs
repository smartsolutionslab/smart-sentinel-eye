using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Logging;
using SmartSentinelEye.Shared.Contracts;
using SmartSentinelEye.Shared.Contracts.SystemVariables;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.SystemVariables.Application.Commands;
using SmartSentinelEye.SystemVariables.Application.Commands.Handlers;
using SmartSentinelEye.SystemVariables.Domain.Variable;

namespace SmartSentinelEye.SystemVariables.Application.EventHandlers;

/// <summary>
/// Wolverine subscriber on <see cref="SystemVariableValueRequestedV1"/>
/// (spec 007 → 005 bridge). Dispatches the existing
/// <see cref="SetVariableValueCommand"/> if the
/// <c>(fab, variableName, rule, causingEventIdentifier)</c> dedup row reserves
/// fresh, so a redelivery or a re-run of the producer becomes a no-op.
///
/// <para>
/// Malformed inputs (invalid VariableName) are logged + dropped;
/// the V1 contract is "Automation requested the variable be set"
/// and a typo at authoring time should already have been caught
/// at <c>POST /rules</c>. The Automation team is the audit owner
/// for those drops.
/// </para>
/// </summary>
public sealed class SystemVariableValueRequestedV1Handler(
    IVariableValueRequestDedupStore dedup,
    SetVariableValueCommandHandler setHandler,
    ILogger<SystemVariableValueRequestedV1Handler> logger)
{
    /// <summary>
    /// Automation's actions are not attributed to a specific
    /// operator; we attach a synthetic well-known identifier so the
    /// downstream audit row still has a non-null
    /// <c>ChangedBy</c>. The literal Guid is fixed across instances.
    /// </summary>
    public static readonly OperatorIdentifier AutomationOperator = OperatorIdentifier.From(new Guid("a07a07a0-7000-7000-8000-000000000007"));

    public async Task Handle(SystemVariableValueRequestedV1 message, CancellationToken cancellationToken)
    {
        Ensure.That(message).IsNotNull();

        var (name, value, _, causingEventIdentifier, metadata, rule) = message;

        if (!TryResolveFab(metadata, name, causingEventIdentifier, out var fab))
        {
            return;
        }

        if (!TryParseVariableName(name, causingEventIdentifier, out var variableName))
        {
            return;
        }

        var reserved = await ReserveAsync(fab, name, rule, causingEventIdentifier, cancellationToken);
        if (!reserved)
        {
            logger.DedupHit(fab, name, causingEventIdentifier);
            return;
        }

        var result = await setHandler.HandleAsync(
            ToSetVariableValueCommand(fab, variableName, value, metadata),
            cancellationToken);

        if (result.IsSuccess)
        {
            return;
        }

        // FR-005 / SC-006: a variable that exists in another fab but not this
        // one gets its own message naming both. Sharing SetVariableValueFailed
        // with malformed input is exactly how #1252 stayed hidden for a
        // release — the fab-scoping bug and a typo looked identical in the log.
        if (result.Error is SetVariableValueError.VariableNotFound)
        {
            logger.VariableNotInFab(fab, name, causingEventIdentifier);
            return;
        }

        logger.SetVariableValueFailed(name, value, causingEventIdentifier, result.Error.Code);
    }

    private Task<bool> ReserveAsync(
        FabIdentifier fab,
        string name,
        Guid? rule,
        Guid causingEventIdentifier,
        CancellationToken cancellationToken) =>
        rule is { } firingRule
            ? dedup.TryReserveAsync(fab, name, rule: firingRule, causingEventIdentifier: causingEventIdentifier, cancellationToken)
            : dedup.TryReserveAsync(fab, name, causingEventIdentifier, cancellationToken);

    private bool TryResolveFab(
        [NotNullWhen(true)] EventMetadata? metadata,
        string name,
        Guid causingEventIdentifier,
        [NotNullWhen(true)] out FabIdentifier? fab)
    {
        fab = null;

        // FR-006: a request that names no fab applies to none. Dropped before
        // the dedup reservation, so it consumes no idempotency key (nor does an
        // invalid name, which is dropped ahead of it too) — and said
        // out loud, because a silent drop here is the shape of #1252.
        if (string.IsNullOrWhiteSpace(metadata?.Fab))
        {
            logger.ValueRequestWithoutFab(name, causingEventIdentifier);
            return false;
        }

        try
        {
            fab = FabIdentifier.From(metadata.Fab);
            return true;
        }
        catch (ArgumentException ex)
        {
            logger.ValueRequestWithUnusableFab(ex, metadata.Fab, name, causingEventIdentifier);
            return false;
        }
    }

    private bool TryParseVariableName(
        string name,
        Guid causingEventIdentifier,
        [NotNullWhen(true)] out VariableName? variableName)
    {
        try
        {
            variableName = VariableName.From(name);
            return true;
        }
        catch (ArgumentException ex)
        {
            logger.InvalidVariableName(ex, name, causingEventIdentifier);
            variableName = null;
            return false;
        }
    }

    private static SetVariableValueCommand ToSetVariableValueCommand(
        FabIdentifier fab,
        VariableName variableName,
        string value,
        EventMetadata metadata)
    {
        return new SetVariableValueCommand(
            fab,
            variableName,
            value,
            AutomationOperator,
            Option<int>.None,
            // The near end of the `event → overlay state` leg, forwarded so
            // the far end can close it. This handler used to *record* the
            // leg here instead, which timed the value write — a prefix
            // ending roughly 750 ms before the tile changed, under the
            // leg's name (#2173). The measurement now belongs to
            // LayoutComposition's ResolvedOverlayTextChangedV3Handler,
            // where the frame is actually pushed.
            metadata.RootIngestedAt is { } accepted
                ? Option<DateTimeOffset>.Some(accepted)
                : Option<DateTimeOffset>.None);
    }
}
