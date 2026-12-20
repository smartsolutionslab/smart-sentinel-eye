namespace SmartSentinelEye.Integration.Tests.Builders.LayoutComposition;

/// <summary>The wire shape of <c>POST /layouts</c>, member names as on the wire.</summary>
internal sealed record CreateLayoutBody(string Name, LayoutGridBody Grid, IReadOnlyList<LayoutTileBody> Tiles);
