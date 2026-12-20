namespace SmartSentinelEye.Integration.Tests.Builders.LayoutComposition;

/// <summary>The wire shape of <c>PUT /walls/{wall}/scenes</c>, member names as on the wire.</summary>
internal sealed record EditWallScenesBody(IReadOnlyList<Guid> Scenes);
