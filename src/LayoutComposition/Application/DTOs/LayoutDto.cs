namespace SmartSentinelEye.LayoutComposition.Application.DTOs;

/// <summary>
/// Read-side projection of a Layout chain returned by
/// <c>GET /layouts/{layoutIdentifier}</c>. Carries every revision in
/// the chain so the management UI can show the full history with one
/// fetch.
///
/// <para>
/// <see cref="Version"/> is the chain's optimistic-concurrency version
/// (ADR-0113). The single-layout read also returns it as an <c>ETag</c>;
/// it is on the body as well so the list endpoint can hand every row a
/// version without the caller re-fetching each one.
/// </para>
/// </summary>
public sealed record LayoutDto(
    Guid LayoutIdentifier,
    int Version,
    /// <summary>
    /// The fab this layout belongs to (spec 017). On the wire so a multi-fab
    /// operator can tell two plants' layouts apart without a second request —
    /// names are unique only within a fab (FR-019), so a listing can hold two
    /// rows of the same name with nothing else to distinguish them.
    /// </summary>
    string Fab,
    string Name,
    DateTimeOffset CreatedAt,
    Guid CreatedBy,
    IReadOnlyList<LayoutRevisionDto> Revisions);

/// <summary>
/// Per-revision row inside <see cref="LayoutDto"/>. The list endpoint
/// returns one row per logical chain — the read model collapses the
/// chain to its "current Published" revision when filtering by state.
/// Spec 010: carries the grid dimensions + tile set (the scalar
/// camera/overlay fields are removed, ADR-0112 §3).
/// </summary>
public sealed record LayoutRevisionDto(
    Guid RevisionIdentifier,
    int RevisionNumber,
    string State,
    int GridRows,
    int GridCols,
    IReadOnlyList<TileDto> Tiles,
    DateTimeOffset CreatedAt,
    Guid CreatedBy,
    DateTimeOffset? PublishedAt,
    DateTimeOffset? ArchivedAt);

/// <summary>
/// Single-row projection for the kiosk picker (FR-016): one entry per
/// chain that currently has a Published revision. Spec 010: carries the
/// grid + tiles of the current Published revision.
/// </summary>
public sealed record PublishedLayoutDto(
    Guid LayoutIdentifier,
    string Name,
    int RevisionNumber,
    int GridRows,
    int GridCols,
    IReadOnlyList<TileDto> Tiles,
    DateTimeOffset PublishedAt);

/// <summary>
/// One tile of a layout grid on the read side: a required camera, an
/// optional overlay (<c>null</c> when unbound), at zero-indexed
/// <c>(Row, Col)</c>, claiming a <c>RowSpan × ColSpan</c> rectangle from
/// that origin (spec 262, ADR-0156 §2). The TS <c>LayoutTile</c> seam type
/// mirrors this shape exactly (plan T015/T030).
/// </summary>
public sealed record TileDto(
    Guid CameraIdentifier,
    Guid? OverlayIdentifier,
    int Row,
    int Col,
    int RowSpan = 1,
    int ColSpan = 1);

/// <summary>One chain in the full list: every revision, with content only where it is current.</summary>
public sealed record ListedLayoutDto(
    Guid LayoutIdentifier,
    int Version,
    string Fab,
    string Name,
    DateTimeOffset CreatedAt,
    Guid CreatedBy,
    IReadOnlyList<ListedLayoutRevisionDto> Revisions);

/// <summary>
/// <c>Tiles</c> is null when it was not sent: the revision is archived and not the newest of its
/// chain. <c>GET /layouts/{layoutIdentifier}</c> has it.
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
