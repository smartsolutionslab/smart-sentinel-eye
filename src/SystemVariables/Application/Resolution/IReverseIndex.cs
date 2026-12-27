namespace SmartSentinelEye.SystemVariables.Application.Resolution;

/// <summary>
/// In-memory reverse-index mapping variable name → overlays that
/// reference it in their label text (spec 005 plan.md). Also caches
/// each overlay's current label text for fast resolution.
///
/// <para>
/// The infrastructure impl is a singleton backed by a
/// <c>ConcurrentDictionary</c>; this interface keeps the Application
/// layer free of concurrency-primitive details for testability.
/// </para>
/// </summary>
public interface IReverseIndex
{
    /// <summary>
    /// Re-parses every label in the overlay's set, replaces any previous
    /// references for that overlay with the union of all labels'
    /// placeholders, and caches the label texts for resolution.
    /// Records <paramref name="revisionNumber"/> as the revision the overlay is held at.
    /// </summary>
    void UpsertOverlayReferences(Guid overlayIdentifier, int revisionNumber, IReadOnlyList<string> labelTexts);

    /// <summary>
    /// Removes every reference from the given overlay and drops its
    /// cached label text, unless the index holds the overlay at a different
    /// revision recorded by a publish or the seed. That is a superseded revision's archive,
    /// which can arrive after its successor's publish. Returns
    /// <see langword="false"/> only in that case and then changes nothing;
    /// otherwise it removes and returns <see langword="true"/>.
    /// </summary>
    bool TryRemoveOverlay(Guid overlayIdentifier, int revisionNumber);

    /// <summary>
    /// Applies a listing entry unless an event has published the overlay or archived the
    /// revision it lists, and records that revision.
    /// Returns whether it was applied.
    /// </summary>
    bool TrySeedOverlayReferences(
        Guid overlayIdentifier, IReadOnlyList<string> labelTexts, int? revisionNumber = null);

    /// <summary>
    /// Returns the overlay identifiers whose labels reference the
    /// given variable name. Empty if the name isn't referenced.
    /// </summary>
    IReadOnlyCollection<Guid> LookupOverlays(string variableName);

    /// <summary>
    /// Returns the cached label texts for an overlay, in ordinal order, or
    /// <c>null</c> if the overlay is unknown to the index (i.e., never
    /// published, or archived). Used by the resolver to recompute each
    /// label's resolved text.
    /// </summary>
    IReadOnlyList<string>? LookupLabelTexts(Guid overlayIdentifier);

    /// <summary>
    /// Returns every overlay identifier currently held in the index.
    /// Used by the variable-archived handler to walk and re-resolve.
    /// </summary>
    IReadOnlyCollection<Guid> AllOverlays();

    /// <summary>Remembers a variable whose change may miss overlays, until the seed completes; ignored afterwards.</summary>
    void NoteChange(UnpushedChange change);

    /// <summary>Marks every published overlay as known and hands over what was noted, the latest change per variable.</summary>
    IReadOnlyCollection<UnpushedChange> CompleteSeed();
}
