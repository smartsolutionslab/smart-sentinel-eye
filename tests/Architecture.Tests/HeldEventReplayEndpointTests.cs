using System.Security.Claims;
using Moq;
using SmartSentinelEye.EventIngestion.Domain.DeadLetter;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.EventIngestion.Domain.SourceMode;
using SmartSentinelEye.ServiceDefaults.Idempotency;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Architecture.Tests;

/// <summary>A held event counts as created for its <c>Idempotency-Key</c>: a retry gets the 202 again and holds nothing new (ADR-0142).</summary>
public class HeldEventReplayEndpointTests
{
    private const string ManualBody =
        """{"deviceId":"press-4","kind":"DoorOpened","occurredAt":"2026-10-15T07:59:00+00:00","payload":{"a":1}}""";

    private static readonly Guid Subject = new("0190a0f0-0000-7000-8000-000000000001");

    [Fact]
    public async Task A_manual_event_sent_again_with_its_key_is_held_once()
    {
        await using var host = HostHolding(Source.Manual, out var held);

        var first = await SendManual(host, "key-1");
        var second = await SendManual(host, "key-1");

        first.Status.ShouldBe(202);
        second.Status.ShouldBe(202);
        second.Location.ShouldBeNullOrEmpty();
        held.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task A_webhook_delivery_sent_again_with_its_key_is_held_once()
    {
        await using var host = HostHolding(Source.Webhook, out var held);
        var token = host.Integration("line-7", "dresden", out _);

        var first = await Deliver(host, token);
        var second = await Deliver(host, token);

        first.Status.ShouldBe(202);
        second.Status.ShouldBe(202);
        held.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task Two_manual_events_with_keys_of_their_own_are_both_held()
    {
        await using var host = HostHolding(Source.Manual, out var held);

        await SendManual(host, "key-1");
        await SendManual(host, "key-2");

        held.Count.ShouldBe(2);
    }

    private static Task<EventIngestionEndpointHost.HostResponse> SendManual(EventIngestionEndpointHost host, string key) =>
        host.SendAsync(
            "POST",
            "/events/manual",
            EventIngestionEndpointHost.Operator(Subject, "dresden"),
            bodyJson: ManualBody,
            headers: new Dictionary<string, string> { ["Idempotency-Key"] = key });

    private static Task<EventIngestionEndpointHost.HostResponse> Deliver(EventIngestionEndpointHost host, string token) =>
        host.SendAsync(
            "POST",
            "/events/webhook/{integrationName}",
            new ClaimsPrincipal(new ClaimsIdentity()),
            route: new Dictionary<string, string> { ["integrationName"] = "line-7" },
            bodyJson: """{"payload":{"a":1}}""",
            headers: new Dictionary<string, string> { ["Authorization"] = "Bearer " + token, ["Idempotency-Key"] = "key-1" },
            query: "?fabId=dresden");

    private static EventIngestionEndpointHost HostHolding(Source source, out List<DeadLetter> held)
    {
        EventIngestionEndpointHost host = new();
        List<DeadLetter> rows = [];
        Dictionary<IdempotencyScope, Guid> completed = [];

        host.AdmissionSource
            .Setup(admission => admission.DeclaredSourceModesAsync(
                It.IsAny<IReadOnlyCollection<FabIdentifier>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<(FabIdentifier Fab, Source Source), EventTypeMode>
            {
                [(FabIdentifier.From("dresden"), source)] = EventTypeMode.Discovery,
            });
        host.AdmissionSource
            .Setup(admission => admission.RegisteredKindsAsync(
                It.IsAny<FabIdentifier>(),
                It.IsAny<IReadOnlyCollection<Kind>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new HashSet<Kind>());
        host.DeadLetters
            .Setup(deadLetters => deadLetters.Add(It.IsAny<DeadLetter>()))
            .Callback<DeadLetter>(rows.Add);
        host.DeadLetters
            .Setup(deadLetters => deadLetters.ExistingAsync(
                It.IsAny<IReadOnlyCollection<(FabIdentifier Fab, EventIdentifier Identifier)>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyCollection<(FabIdentifier Fab, EventIdentifier Identifier)> candidates, CancellationToken _) =>
                candidates.Where(candidate => rows.Any(row => row.Event == candidate.Identifier)).ToHashSet());
        host.IdempotencyStore
            .Setup(store => store.BeginAsync(It.IsAny<IdempotencyScope>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IdempotencyScope scope, CancellationToken _) => completed.TryGetValue(scope, out var identifier)
                ? IdempotencyReservation.CompletedWith(identifier)
                : IdempotencyReservation.ReservedAs(new IdempotencyClaim(scope, EventIngestionEndpointHost.Now.UtcDateTime)));
        host.IdempotencyStore
            .Setup(store => store.CompleteAsync(It.IsAny<IdempotencyClaim>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Callback((IdempotencyClaim claim, Guid identifier, CancellationToken _) => completed[claim.Scope] = identifier)
            .Returns(Task.CompletedTask);

        held = rows;
        return host;
    }
}
