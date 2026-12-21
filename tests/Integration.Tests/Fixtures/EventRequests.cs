using SmartSentinelEye.Integration.Tests.Builders.EventIngestion;

namespace SmartSentinelEye.Integration.Tests.Fixtures;

/// <summary>
/// Event-ingestion requests shared by the test classes. A helper returns the response and asserts
/// nothing: what a call must answer is the calling test's claim.
/// </summary>
internal static class EventRequests
{
    internal static Task<HttpResponseMessage> IngestManualAsync(HttpClient client, IngestManualEventBody body) =>
        client.PostAsJsonAsync("/events/manual", body);
}
