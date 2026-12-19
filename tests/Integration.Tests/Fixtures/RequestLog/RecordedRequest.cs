using System.Text.Json;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Integration.Tests.Fixtures.RequestLog;

/// <summary>What the recorder saw of one request, before any role is applied.</summary>
internal sealed record RecordedRequest(
    Uri Uri,
    string Method,
    IReadOnlyDictionary<string, string> Headers,
    string? ContentType,
    byte[]? BodyBytes,
    string? BodyType,
    long? BodyLength)
{
    private static readonly HashSet<string> TransportHeaders = new(StringComparer.Ordinal)
    {
        "host",
        "content-length",
        "transfer-encoding",
        "traceparent",
        "tracestate",
        "baggage",
        "user-agent",
        "accept-encoding",
        "content-type",
    };

    internal int Sequence { get; init; }

    internal static async Task<RecordedRequest> CaptureAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        Ensure.That(request).IsNotNull();

        var content = request.Content;
        var (bytes, type, length) = await CaptureBodyAsync(content, cancellationToken);

        return new RecordedRequest(
            request.RequestUri ?? new Uri("about:blank"),
            request.Method.Method,
            CaptureHeaders(request),
            content?.Headers.ContentType?.MediaType,
            bytes,
            type,
            length);
    }

    private static async Task<(byte[]? Bytes, string? Type, long? Length)> CaptureBodyAsync(
        HttpContent? content,
        CancellationToken cancellationToken)
    {
        switch (content)
        {
            case null:
                return (null, null, null);
            case JsonContent json:
                // Serialising the value again leaves the content unbuffered for the pipeline.
                return (JsonSerializer.SerializeToUtf8Bytes(json.Value, json.ObjectType, JsonSerializerOptions.Web), null, null);
            case ByteArrayContent:
                var bytes = await content.ReadAsByteArrayAsync(cancellationToken);
                return (bytes, content.GetType().Name, bytes.Length);
            default:
                return (null, content.GetType().Name, content.Headers.ContentLength);
        }
    }

    private static SortedDictionary<string, string> CaptureHeaders(HttpRequestMessage request)
    {
        SortedDictionary<string, string> headers = new(StringComparer.Ordinal);
        var all = request.Headers.AsEnumerable();
        if (request.Content is not null)
        {
            all = all.Concat(request.Content.Headers);
        }

        foreach (var (name, values) in all)
        {
            var lower = name.ToLowerInvariant();
            if (!TransportHeaders.Contains(lower))
            {
                headers[lower] = string.Join(", ", values);
            }
        }

        return headers;
    }
}
