using SmartSentinelEye.Integration.Tests.Builders.EventIngestion;

namespace SmartSentinelEye.Integration.Tests.Fixtures;

/// <summary>
/// Event-ingestion requests shared by the test classes. A helper returns the response and asserts
/// nothing: what a call must answer is the calling test's claim.
/// </summary>
internal static class EventRequests
{
    internal static async Task<HttpResponseMessage> IngestManualAsync(
        HttpClient client,
        IngestManualEventBody body,
        string? fab,
        string? key,
        CancellationToken cancellationToken)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, fab is null ? "/events/manual" : $"/events/manual?fabId={fab}")
        {
            Content = JsonContent.Create(body),
        };
        if (key is not null)
        {
            request.Headers.TryAddWithoutValidation("Idempotency-Key", key);
        }

        return await client.SendAsync(request, cancellationToken);
    }
}
