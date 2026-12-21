namespace SmartSentinelEye.Integration.Tests.Builders.OverlayDesigner;

/// <summary>The wire shape of <c>POST /overlays</c>, member names as on the wire.</summary>
internal sealed record CreateOverlayBody(string Name, IReadOnlyList<OverlayElementBody?> Elements);
