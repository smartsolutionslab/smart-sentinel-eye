using Microsoft.Extensions.Http.Resilience;
using Polly;
using SmartSentinelEye.Integration.Tests.Fixtures.RequestLog;
using SmartSentinelEye.ServiceDefaults.Resilience;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Integration.Tests.Fixtures;

/// <summary>
/// The client defaults every <see cref="HttpClient"/> the fixture hands out is
/// built with.
///
/// <para>
/// Extracted from <see cref="AspireFixture"/> so that what the suite's clients
/// are configured with can be constructed — and therefore asserted on — without
/// booting the stack. As an anonymous lambda inside <c>InitializeAsync</c> it was
/// reachable only by starting every container, which is why the wiring itself
/// had no cheap test.
/// </para>
/// </summary>
internal static class FixtureHttpClients
{
    internal static void Configure(IHttpClientBuilder http) =>
        Configure(http, RequestLogSink.FromEnvironment());

    internal static void Configure(
        IHttpClientBuilder http,
        RequestLogSink? sink)
    {
        Ensure.That(http).IsNotNull();

        // Outermost, so a retried request is recorded once.
        if (sink is not null)
        {
            http.AddHttpMessageHandler(services => new RequestRecordingHandler(
                sink,
                services.GetService<DistributedApplicationModel>()));
        }

        // ADR-0143's narrowing lives inside AddServiceDefaults, which no test
        // project calls. Unless the fixture applies it here, its clients keep the
        // library's own predicate, which reads the outcome and never the method —
        // so a POST is retried exactly like a GET (#2129).
        var resilience = http.AddStandardResilienceHandler(IdempotentRetry.RetryIdempotentMethodsOnly);

        // All clients share one breaker, so failures one test provokes would refuse the next test's requests.
        resilience.Configure(options => options.CircuitBreaker.ShouldHandle = static _ => PredicateResult.False());
    }
}
