namespace SmartSentinelEye.Integration.Tests.Builders.LayoutComposition;

/// <summary>The wire shape of <c>POST /walls</c>, member names as on the wire.</summary>
internal sealed record CreateWallBody(string Name, IReadOnlyList<Guid> Scenes);
