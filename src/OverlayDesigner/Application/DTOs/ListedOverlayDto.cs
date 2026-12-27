namespace SmartSentinelEye.OverlayDesigner.Application.DTOs;

/// <summary>
/// One overlay chain in <c>GET /overlays</c>: every revision, but the elements only of those a
/// listing can describe or act on. <c>GET /overlays/{overlayIdentifier}</c> carries them all.
/// </summary>
public sealed record ListedOverlayDto(
    Guid OverlayIdentifier,
    int Version,
    string Name,
    DateTimeOffset CreatedAt,
    Guid CreatedBy,
    IReadOnlyList<ListedOverlayRevisionDto> Revisions);

/// <summary>
/// <c>Elements</c> is null when they are left out: the revision is Archived and not the newest of its chain.
/// </summary>
public sealed record ListedOverlayRevisionDto(
    Guid RevisionIdentifier,
    int RevisionNumber,
    string State,
    IReadOnlyList<OverlayElementDto>? Elements,
    DateTimeOffset CreatedAt,
    Guid CreatedBy,
    DateTimeOffset? PublishedAt,
    DateTimeOffset? ArchivedAt);
