using System.Linq.Expressions;
using SmartSentinelEye.OverlayDesigner.Application.Queries;
using SmartSentinelEye.OverlayDesigner.Domain.Overlay;

namespace SmartSentinelEye.OverlayDesigner.Application.DTOs;

internal static class OverlayMappings
{
    public static OverlayDto ToOverlayDto(this Overlay overlay) =>
        new(
            OverlayIdentifier: overlay.Id.Value,
            Version: overlay.Version,
            Name: overlay.Name.Value,
            CreatedAt: overlay.Creation.At,
            CreatedBy: overlay.Creation.By.Value,
            Revisions: overlay.Revisions
                .OrderBy(revision => revision.Number.Value)
                .Select(ToDto)
                .ToList());

    public static OverlayRevisionDto ToDto(this Revision revision) =>
        new(
            RevisionIdentifier: revision.Id.Value,
            RevisionNumber: revision.Number.Value,
            State: revision.State.Value,
            Elements: [.. revision.Elements.Select(ToDto)],
            CreatedAt: revision.Creation.At,
            CreatedBy: revision.Creation.By.Value,
            PublishedAt: revision.PublishedAt?.Value,
            ArchivedAt: revision.ArchivedAt?.Value);

    public static OverlayElementDto ToDto(this OverlayElement element) =>
        new(
            Kind: element.Kind.Value,
            Color: element.Color.Value,
            NormalizedX: element.Position.X,
            NormalizedY: element.Position.Y,
            NormalizedWidth: element.Size.Width,
            NormalizedHeight: element.Size.Height,
            Text: element.Text?.Value,
            FontSizePx: element.Text?.FontSizePx);

    public static PublishedOverlayDto ToPublishedOverlayDto(
        this Revision published, OverlayIdentifier overlay, OverlayName name) =>
        new(
            OverlayIdentifier: overlay.Value,
            Name: name.Value,
            RevisionNumber: published.Number.Value,
            Elements: [.. published.Elements.Select(ToDto)],
            PublishedAt: published.PublishedAt!.Value,
            Publication: published.Publication?.Value);

    // One statement, so a chain's version and its content come from the same snapshot.
    public static Expression<Func<Overlay, ListedOverlayRow>> ToListedOverlayRowExpression() =>
        overlay => new ListedOverlayRow(
            overlay.Id,
            overlay.Version,
            overlay.Name,
            overlay.Creation,
            overlay.Revisions
                .Select(revision => new ListedRevisionRow(
                    revision.Id,
                    revision.Number,
                    revision.State,
                    revision.Creation,
                    revision.PublishedAt,
                    revision.ArchivedAt,
                    revision.Elements
                        .Where(_ => revision.State != OverlayRevisionState.Archived
                            || revision.Number == overlay.Revisions
                                .OrderByDescending(other => other.Number)
                                .First().Number)
                        .ToList()))
                .ToList());

    public static ListedOverlayDto ToListedOverlayDto(this ListedOverlayRow row)
    {
        var newest = row.Revisions.Max(revision => revision.Number);

        return new(
            OverlayIdentifier: row.Overlay.Value,
            Version: row.Version,
            Name: row.Name.Value,
            CreatedAt: row.Creation.At,
            CreatedBy: row.Creation.By.Value,
            Revisions: row.Revisions
                .OrderBy(revision => revision.Number)
                .Select(revision => revision.ToListedRevisionDto(newest))
                .ToList());
    }

    // Decided by the rule and not by an empty list, which would hide a revision that lost its content.
    private static ListedOverlayRevisionDto ToListedRevisionDto(this ListedRevisionRow revision, OverlayRevisionNumber newest) =>
        new(
            RevisionIdentifier: revision.Revision.Value,
            RevisionNumber: revision.Number.Value,
            State: revision.State.Value,
            Elements: revision.State == OverlayRevisionState.Archived && revision.Number != newest
                ? null
                : [.. revision.Elements.OrderBy(element => element.Ordinal.Value).Select(ToDto)],
            CreatedAt: revision.Creation.At,
            CreatedBy: revision.Creation.By.Value,
            PublishedAt: revision.PublishedAt?.Value,
            ArchivedAt: revision.ArchivedAt?.Value);
}
