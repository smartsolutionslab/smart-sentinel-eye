using System.Text.Json.Serialization;

namespace SmartSentinelEye.Integration.Tests.Builders.OverlayDesigner;

/// <summary>The wire shape of one overlay element, member names as on the wire.</summary>
internal sealed record OverlayElementBody(
    string Kind,
    string? Color,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Text,
    decimal NormalizedX,
    decimal NormalizedY,
    decimal NormalizedWidth,
    decimal NormalizedHeight,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? FontSizePx);
