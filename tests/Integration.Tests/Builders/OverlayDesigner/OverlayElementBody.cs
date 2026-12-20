namespace SmartSentinelEye.Integration.Tests.Builders.OverlayDesigner;

/// <summary>The wire shape of one overlay element, member names as on the wire.</summary>
internal sealed record OverlayElementBody(
    string Kind,
    string Color,
    string? Text,
    decimal NormalizedX,
    decimal NormalizedY,
    decimal NormalizedWidth,
    decimal NormalizedHeight,
    int? FontSizePx);
