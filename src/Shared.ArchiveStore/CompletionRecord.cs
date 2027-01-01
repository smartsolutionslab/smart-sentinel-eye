using System.Text.Json.Serialization;

namespace SmartSentinelEye.Shared.ArchiveStore;

/// <summary>Stands beside archived content once that is whole (ADR-0213).</summary>
public sealed record CompletionRecord(
    [property: JsonPropertyName("events")] long Rows,
    [property: JsonPropertyName("md5")] string Md5,
    [property: JsonPropertyName("bytes")] long Bytes,
    [property: JsonPropertyName("etag")] string? ETag)
{
    // Content restored without its attributes has no ETag, and two missing ones prove nothing.
    public bool Names(string? etag) => !string.IsNullOrEmpty(etag) && ETag == etag;
}

internal sealed record StoredContent(string? ETag, long Bytes);
