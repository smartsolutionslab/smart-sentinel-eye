namespace SmartSentinelEye.LayoutComposition.Application.DTOs;

/// <summary>
/// One layout chain in <c>GET /layouts</c>: every revision, but the tiles only of those a
/// listing can describe or act on. <c>GET /layouts/{layoutIdentifier}</c> carries them all.
/// </summary>
public sealed record ListedLayoutDto(
    Guid LayoutIdentifier,
    int Version,
    string Fab,
    string Name,
    DateTimeOffset CreatedAt,
    Guid CreatedBy,
    IReadOnlyList<ListedLayoutRevisionDto> Revisions);

/// <summary>
/// <c>Tiles</c> is null when they are left out: the revision is Archived and not the newest of its chain.
/// </summary>
public sealed record ListedLayoutRevisionDto(
    Guid RevisionIdentifier,
    int RevisionNumber,
    string State,
    int GridRows,
    int GridCols,
    IReadOnlyList<TileDto>? Tiles,
    DateTimeOffset CreatedAt,
    Guid CreatedBy,
    DateTimeOffset? PublishedAt,
    DateTimeOffset? ArchivedAt);
