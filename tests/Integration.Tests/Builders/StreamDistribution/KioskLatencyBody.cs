using System.Text.Json.Serialization;

namespace SmartSentinelEye.Integration.Tests.Builders.StreamDistribution;

/// <summary>The wire shape of <c>POST /streams/kiosk-latency</c>; an unset member is left out.</summary>
internal sealed record KioskLatencyBody(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Measurement,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? Camera,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? ElapsedMilliseconds);
