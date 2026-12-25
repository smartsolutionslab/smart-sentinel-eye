using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using SmartSentinelEye.EventIngestion.Application.Commands;
using SmartSentinelEye.EventIngestion.Application.Commands.Handlers;
using SmartSentinelEye.EventIngestion.Application.Ingress;
using SmartSentinelEye.EventIngestion.Application.Tests.Fakes;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.EventIngestion.Application.Tests.Commands;

[Collection(IngestVolumeCollection.Name)]
public class IngestEventHeldOnceTests
{
    private static readonly DateTimeOffset Now =
        DateTimeOffset.Parse("2026-05-28T08:14:33.040Z", CultureInfo.InvariantCulture);

    private static readonly FabIdentifier Berlin = FabIdentifier.From("berlin");
    private static readonly FabIdentifier Munich = FabIdentifier.From("munich");

    private readonly InMemoryEventRepository events = new();
    private readonly InMemoryDeadLetterRepository deadLetters = new();
    private readonly InMemoryEventTypeAdmissionSource discovery = new();

    public IngestEventHeldOnceTests()
    {
        discovery.DeclareDiscovery(Berlin, Source.Manual);
        discovery.DeclareDiscovery(Munich, Source.Manual);
    }

    [Fact]
    public async Task A_held_event_delivered_again_is_held_without_a_second_dead_letter()
    {
        var envelope = Envelope(Berlin, EventIdentifier.New());

        await IngestAsync(envelope);
        var again = await IngestAsync(envelope);

        again.Error.ShouldBeOfType<IngestEventError.EventTypeHeld>();
        deadLetters.DeadLetters.ShouldHaveSingleItem().Event.ShouldBe(envelope.Identifier);
    }

    [Fact]
    public async Task A_held_event_delivered_again_in_a_batch_writes_no_second_dead_letter()
    {
        var known = Envelope(Berlin, EventIdentifier.New());
        var fresh = Envelope(Berlin, EventIdentifier.New());

        await IngestBatchAsync(known);
        var result = await IngestBatchAsync(known, fresh);

        result.Refused.ShouldBeEmpty();
        deadLetters.DeadLetters.Select(deadLetter => deadLetter.Event)
            .ShouldBe([known.Identifier, fresh.Identifier]);
    }

    [Fact]
    public async Task A_batch_that_fell_back_to_single_stores_does_not_repeat_its_holds()
    {
        var envelope = Envelope(Berlin, EventIdentifier.New());

        await IngestBatchAsync(envelope);
        await IngestAsync(envelope);

        deadLetters.DeadLetters.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task Two_fabs_sharing_an_event_identifier_each_get_their_dead_letter()
    {
        var identifier = EventIdentifier.New();

        await IngestAsync(Envelope(Berlin, identifier));
        await IngestAsync(Envelope(Munich, identifier));

        deadLetters.DeadLetters.Select(deadLetter => deadLetter.Fab).ShouldBe([Berlin, Munich]);
    }

    [Fact]
    public async Task A_batch_without_holds_does_not_look_for_dead_letters()
    {
        InMemoryEventTypeAdmissionSource undeclared = new();
        IngestEventBatchCommandHandler handler = new(
            events, deadLetters, new FakeClock(Now), new EventTypeAdmission(undeclared),
            NullLogger<IngestEventBatchCommandHandler>.Instance);

        await handler.HandleAsync(
            new IngestEventBatchCommand([Envelope(Berlin, EventIdentifier.New())]), CancellationToken.None);

        events.Events.ShouldHaveSingleItem();
        deadLetters.ExistingQueries.ShouldBe(0);
    }

    private static EventEnvelope Envelope(FabIdentifier fab, EventIdentifier identifier) =>
        new(
            identifier,
            fab,
            Source.Manual,
            DeviceIdentifier.From("station-4"),
            Kind.From("NobodyDeclaredThis"),
            OccurredAt.From(Now),
            Payload.From("{\"cycleId\":\"abc\"}"));

    private Task<Result<EventIdentifier, IngestEventError>> IngestAsync(EventEnvelope envelope) =>
        new IngestEventCommandHandler(
            events, deadLetters, new FakeClock(Now), new EventTypeAdmission(discovery),
            NullLogger<IngestEventCommandHandler>.Instance)
            .HandleAsync(new IngestEventCommand(envelope), CancellationToken.None);

    private Task<IngestEventBatchResult> IngestBatchAsync(params EventEnvelope[] envelopes) =>
        new IngestEventBatchCommandHandler(
            events, deadLetters, new FakeClock(Now), new EventTypeAdmission(discovery),
            NullLogger<IngestEventBatchCommandHandler>.Instance)
            .HandleAsync(new IngestEventBatchCommand(envelopes), CancellationToken.None);
}
