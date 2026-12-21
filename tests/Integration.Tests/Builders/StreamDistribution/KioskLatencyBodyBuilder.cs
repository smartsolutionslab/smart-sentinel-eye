using System.Text.Json.Nodes;

namespace SmartSentinelEye.Integration.Tests.Builders.StreamDistribution;

/// <summary>The wire shape of <c>POST /streams/kiosk-latency</c>: an empty object.</summary>
internal static class KioskLatencyBodyBuilder
{
    public static JsonObject Build() => [];
}
