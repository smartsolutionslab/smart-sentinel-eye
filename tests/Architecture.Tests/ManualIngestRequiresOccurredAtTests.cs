using System.Security.Claims;
using Moq;
using SmartSentinelEye.EventIngestion.Domain.Event;
using EventAggregate = SmartSentinelEye.EventIngestion.Domain.Event.Event;

namespace SmartSentinelEye.Architecture.Tests;

public class ManualIngestRequiresOccurredAtTests
{
    private const string Manual = "/events/manual";

    private const string BadRequestType = "https://tools.ietf.org/html/rfc9110#section-15.5.1";

    private const string Detail = "occurredAt is required and was absent or null.";

    private static readonly Guid Subject = new("0190a0f0-0000-7000-8000-000000000001");

    [Fact]
    public async Task A_manual_ingest_with_no_occurredAt_is_refused_with_400_and_stores_nothing()
    {
        await using var host = new EventIngestionEndpointHost();

        var response = await host.SendAsync(
            "POST",
            Manual,
            Caller("dresden"),
            bodyJson: """{"deviceId":"press-4","kind":"DoorOpened","payload":{"a":1}}""");

        response.Status.ShouldBe(400);
        response.Body.ShouldBe(Refusal());
        host.Events.Verify(events => events.Add(It.IsAny<EventAggregate>()), Times.Never);
    }

    [Fact]
    public async Task A_manual_ingest_with_a_null_occurredAt_is_refused_with_the_same_400()
    {
        await using var host = new EventIngestionEndpointHost();

        var response = await host.SendAsync(
            "POST",
            Manual,
            Caller("dresden"),
            bodyJson: """{"deviceId":"press-4","kind":"DoorOpened","occurredAt":null,"payload":{"a":1}}""");

        response.Status.ShouldBe(400);
        response.Body.ShouldBe(Refusal());
        host.Events.Verify(events => events.Add(It.IsAny<EventAggregate>()), Times.Never);
    }

    [Fact]
    public async Task A_keyed_manual_ingest_with_no_occurredAt_reserves_no_key()
    {
        await using var host = new EventIngestionEndpointHost();

        var response = await host.SendAsync(
            "POST",
            Manual,
            Caller("dresden"),
            bodyJson: """{"deviceId":"press-4","kind":"DoorOpened","payload":{"a":1}}""",
            headers: new Dictionary<string, string> { ["Idempotency-Key"] = "key-1" });

        response.Status.ShouldBe(400);
        response.Body.ShouldBe(Refusal());
        host.IdempotencyStore.VerifyNoOtherCalls();
        host.Events.Verify(events => events.Add(It.IsAny<EventAggregate>()), Times.Never);
    }

    private static string Refusal() =>
        EventIngestionEndpointHost.Problem(400, "EVENT_INVALID_INPUT", Detail, BadRequestType);

    private static ClaimsPrincipal Caller(params string[] fabs) => EventIngestionEndpointHost.Operator(Subject, fabs);
}
