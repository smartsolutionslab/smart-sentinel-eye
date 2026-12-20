namespace SmartSentinelEye.Integration.Tests.Builders.LayoutComposition;

/// <summary>The wire shape of <c>PATCH /layouts/{layout}/revisions/{revision}</c>, member names as on the wire.</summary>
internal sealed record EditLayoutRevisionBody(LayoutGridBody Grid, IReadOnlyList<LayoutTileBody> Tiles);
