using System.IO;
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
    private static readonly HashSet<string> TransportHeaders =
    [
        with(StringComparer.Ordinal),
        "host",
        "content-length",
        "transfer-encoding",
        "traceparent",
        "tracestate",
        "baggage",
        "user-agent",
        "accept-encoding",
        "content-type",
    ];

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
            MediaTypeOf(content),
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
                // CopyToAsync serialises with the content's own options and leaves the content unbuffered for the pipeline.
                using (MemoryStream copy = new())
                {
                    await json.CopyToAsync(copy, cancellationToken);

                    return (copy.ToArray(), null, null);
                }
            case ByteArrayContent:
                var bytes = await content.ReadAsByteArrayAsync(cancellationToken);
                return (bytes, content.GetType().Name, bytes.Length);
            default:
                return (null, content.GetType().Name, content.Headers.ContentLength);
        }
    }

    // NonValidated reads the strings as they were added, so recording never parses or normalises what goes on the wire.
    private static string? MediaTypeOf(HttpContent? content)
    {
        if (content is null || !content.Headers.NonValidated.Contains("Content-Type"))
        {
            return null;
        }

        var mediaType = content.Headers.NonValidated["Content-Type"].ToString().Split(';')[0].Trim();

        return mediaType.Length == 0 ? null : mediaType;
    }

    private static SortedDictionary<string, string> CaptureHeaders(HttpRequestMessage request)
    {
        SortedDictionary<string, string> headers = [with(StringComparer.Ordinal)];
        var all = request.Headers.NonValidated.Select(header => (header.Key, Value: header.Value.ToString()));
        if (request.Content is not null)
        {
            all = all.Concat(request.Content.Headers.NonValidated.Select(header => (header.Key, Value: header.Value.ToString())));
        }

        foreach (var (name, value) in all)
        {
            var lower = name.ToLowerInvariant();
            if (!TransportHeaders.Contains(lower))
            {
                headers[lower] = value;
            }
        }

        return headers;
    }
}
