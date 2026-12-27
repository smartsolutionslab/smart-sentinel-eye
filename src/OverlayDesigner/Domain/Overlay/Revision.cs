using System.Diagnostics.CodeAnalysis;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.OverlayDesigner.Domain.Overlay;

/// <summary>
/// Per-edit revision within an Overlay chain. Owned by the
/// <see cref="Overlay"/> aggregate; mutators are package-internal so
/// the aggregate is the sole entry point and the at-most-one-Published
/// invariant lives inside one transaction.
/// </summary>
public sealed class Revision
{
    private readonly List<OverlayElement> elements = [];

    public OverlayRevisionIdentifier Id { get; private set; }

    public OverlayRevisionNumber Number { get; private set; }

    public OverlayRevisionState State { get; private set; } = null!;

    /// <summary>
    /// The ordered, non-empty set of elements this revision carries (spec
    /// 150; spec 300 / ADR-0165 renamed from <c>Labels</c>). Replaced
    /// atomically via <see cref="ReplaceElements"/> — there is no
    /// per-element mutator (FR-006). Sorted by
    /// <see cref="OverlayElement.Ordinal"/> on every access rather than
    /// trusted to arrive that way: EF's owned-collection mapping for
    /// <c>overlay_revision_elements</c> has no explicit <c>.OrderBy(...)</c>
    /// configured, so the ordering every consumer needs — DTO mapping,
    /// <see cref="Overlay.Publish"/>'s event, <see cref="Overlay.BranchDraft"/>'s
    /// ordinal reassignment — would otherwise depend on EF's current
    /// single-query materialization strategy implicitly ordering by key
    /// rather than on a contract this type owns and enforces itself.
    /// </summary>
    [SuppressMessage(
        "Major Code Smell",
        "S2365:Properties should not make collection or array copies",
        Justification = "The sorted copy is the contract: callers get ordinal order whatever order EF materialised.")]
    public IReadOnlyList<OverlayElement> Elements => [.. elements.OrderBy(element => element.Ordinal.Value)];

    public Creation Creation { get; private set; } = null!;

    public PublishedAt? PublishedAt { get; private set; }

    /// <summary>
    /// The latest publication of this revision, null if it was never published.
    /// Kept through a revert, so the chain does not hand the number out again.
    /// </summary>
    public PublicationNumber? Publication { get; private set; }

    public ArchivedAt? ArchivedAt { get; private set; }

    private Revision() { }

    internal static Revision NewDraft(
        OverlayRevisionNumber number,
        IReadOnlyList<OverlayElement> elements,
        DateTimeOffset createdAt,
        OperatorIdentifier createdBy)
    {
        Revision revision = new()
        {
            Id = OverlayRevisionIdentifier.New(),
            Number = number,
            State = OverlayRevisionState.Draft,
            Creation = Creation.From(CreatedAt.From(createdAt), createdBy),
        };
        revision.elements.AddRange(CloneWithOrdinals(elements));
        return revision;
    }

    internal static Revision Branch(
        OverlayRevisionNumber number,
        IReadOnlyList<OverlayElement> elements,
        DateTimeOffset createdAt,
        OperatorIdentifier createdBy) =>
        // Copy the base revision's elements: each is mapped as an EF-owned
        // entity keyed on its owner revision, so the branched revision must
        // own its own instances. Sharing the same CLR OverlayElement across
        // two revisions makes EF try to re-key the owned entity onto a new
        // principal and throws. NewDraft already clones per element (FR-007),
        // so Branch is a straight delegation to it.
        NewDraft(number, elements, createdAt, createdBy);

    /// <summary>
    /// Deep-copies every element — including each element's owned
    /// <c>Position</c>/<c>Size</c>/<c>Text</c> and its <c>Color</c>, since
    /// those are themselves owned entities keyed on the element (spec 060;
    /// spec 300 ADR-0165), via <see cref="OverlayElement.DeepClone"/> — and
    /// reassigns dense zero-based ordinals from the given order (FR-005,
    /// FR-007). This is the highest-risk line in the backend change: without
    /// the per-element clone, EF tries to re-key an owned entity onto a new
    /// principal and throws.
    /// </summary>
    private static IEnumerable<OverlayElement> CloneWithOrdinals(IReadOnlyList<OverlayElement> source)
    {
        for (var i = 0; i < source.Count; i++)
        {
            yield return source[i].DeepClone().AtOrdinal(i);
        }
    }

    internal void Publish(DateTimeOffset publishedAt, PublicationNumber publication)
    {
        if (State != OverlayRevisionState.Draft)
        {
            throw new InvalidOperationException(
                $"Revision {Number} cannot transition {State} -> Published.");
        }
        State = OverlayRevisionState.Published;
        PublishedAt = PublishedAt.From(publishedAt);
        Publication = publication;
    }

    internal void Revert()
    {
        if (State != OverlayRevisionState.Published)
        {
            throw new InvalidOperationException(
                $"Revision {Number} cannot transition {State} -> Draft (Revert).");
        }
        State = OverlayRevisionState.Draft;
        PublishedAt = null;
    }

    /// <summary>
    /// Atomically replaces this Draft revision's entire element set
    /// (FR-006). Mirrors <c>LayoutComposition.Revision.ReplaceTiles</c>: the
    /// owning aggregate validates the set invariants before calling; only
    /// the Draft-state guard lives here (a programmer error to edit a
    /// non-Draft revision — throws as before).
    /// </summary>
    internal void ReplaceElements(IReadOnlyList<OverlayElement> newElements)
    {
        Ensure.That(newElements).IsNotNull();
        if (State != OverlayRevisionState.Draft)
        {
            throw new InvalidOperationException(
                $"Revision {Number} is {State}; only Draft revisions are editable.");
        }
        elements.Clear();
        elements.AddRange(CloneWithOrdinals(newElements));
    }

    internal void Archive(DateTimeOffset archivedAt)
    {
        if (State == OverlayRevisionState.Archived)
        {
            // Idempotent — re-archiving an Archived revision is a no-op.
            return;
        }
        State = OverlayRevisionState.Archived;
        ArchivedAt = ArchivedAt.From(archivedAt);
    }
}
