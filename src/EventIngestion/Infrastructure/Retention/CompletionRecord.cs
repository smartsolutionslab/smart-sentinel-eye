using System.Text.Json.Serialization;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Retention;

/// <summary>Stands beside a day's content once that is whole (ADR-0213).</summary>
internal sealed record CompletionRecord(
    [property: JsonPropertyName("events")] long Events,
    [property: JsonPropertyName("md5")] string Md5,
    [property: JsonPropertyName("bytes")] long Bytes,
    [property: JsonPropertyName("etag")] string? ETag)
{
    // Content restored without its attributes has no ETag, and two missing ones prove nothing.
    public bool Names(string? etag) => !string.IsNullOrEmpty(etag) && ETag == etag;
}

internal sealed record StoredContent(string? ETag, long Bytes);
