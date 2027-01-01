using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.SystemVariables.Domain.Variable;

namespace SmartSentinelEye.SystemVariables.Application.Resolution;

/// <summary>
/// The variables of one fab as one fan-out sees them. The variable that started the fan-out comes
/// from its event; every other one is read once, however many overlays carry its placeholder.
/// Variables that are unset, archived or unknown are absent, so their placeholders stay literal.
/// </summary>
internal sealed class FanOutSnapshots(
    IVariableRepository variables,
    FabIdentifier fab,
    VariableName origin,
    Option<VariableSnapshotEntry> originEntry)
{
    private readonly Dictionary<string, Option<VariableSnapshotEntry>> entries =
        new(StringComparer.Ordinal) { [origin.Value] = originEntry };

    /// <summary>
    /// Call it after the version advance: its row locks are what make two concurrent changes to one
    /// overlay see each other's values.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, VariableSnapshotEntry>> ForLabelsAsync(
        IReadOnlyList<string> labelTexts, CancellationToken cancellationToken)
    {
        Dictionary<string, VariableSnapshotEntry> snapshot = [with(StringComparer.Ordinal)];
        foreach (var name in labelTexts.SelectMany(PlaceholderParser.ExtractNames).Distinct(StringComparer.Ordinal))
        {
            var entry = await EntryAsync(name, cancellationToken);
            if (entry.HasValue)
            {
                snapshot[name] = entry.Value;
            }
        }

        return snapshot;
    }

    private async Task<Option<VariableSnapshotEntry>> EntryAsync(string name, CancellationToken cancellationToken)
    {
        if (!entries.TryGetValue(name, out var entry))
        {
            entry = await ReadAsync(name, cancellationToken);
            entries[name] = entry;
        }

        return entry;
    }

    private async Task<Option<VariableSnapshotEntry>> ReadAsync(string name, CancellationToken cancellationToken)
    {
        VariableName parsed;
        try
        { parsed = VariableName.From(name); }
        catch (ArgumentException) { return Option<VariableSnapshotEntry>.None; }

        // The fab that changed, not any fab: the overlay is a fab-neutral template (ADR-0115).
        var found = await variables.GetByNameAsync(fab, parsed, cancellationToken);
        return found.HasValue
            ? EntryOf(found.Value.Value, found.Value.BooleanLabels)
            : Option<VariableSnapshotEntry>.None;
    }

    public static Option<VariableSnapshotEntry> EntryOf(VariableValue value, BooleanLabels? labels) =>
        value is VariableValue.Unset
            ? Option<VariableSnapshotEntry>.None
            : Option<VariableSnapshotEntry>.Some(new VariableSnapshotEntry(value, labels));
}
