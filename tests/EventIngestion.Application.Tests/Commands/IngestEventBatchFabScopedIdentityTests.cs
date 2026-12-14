using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using SmartSentinelEye.EventIngestion.Application.Commands;
using SmartSentinelEye.EventIngestion.Application.Commands.Handlers;
using SmartSentinelEye.EventIngestion.Application.Ingress;
using SmartSentinelEye.EventIngestion.Application.Tests.Fakes;
using SmartSentinelEye.EventIngestion.Domain.Event;

namespace SmartSentinelEye.EventIngestion.Application.Tests.Commands;

[Collection(IngestVolumeCollection.Name)]
public class IngestEventBatchFabScopedIdentityTests
{
    private static readonly DateTimeOffset Now =
        DateTimeOffset.Parse("2026-05-28T08:14:33.040Z", CultureInfo.InvariantCulture);

    private static readonly FabIdentifier Munich = FabIdentifier.From("munich");

    private static readonly FabIdentifier Dresden = FabIdentifier.From("dresden");

    private static EventEnvelope BuildEnvelope(
        FabIdentifier fab,
        EventIdentifier identifier,
        DateTimeOffset? occurredAt = null) =>
        new(
            identifier,
            fab,
            Source.Plc,
            DeviceIdentifier.From("station-4"),
            Kind.From("PlcCycleStart"),
            OccurredAt.From(occurredAt ?? Now),
            Payload.From("{\"cycleId\":\"abc\"}"));

    private static IngestEventBatchCommandHandler Handler(InMemoryEventRepository repository) =>
        new(
            repository,
            new InMemoryDeadLetterRepository(),
            new FakeClock(Now),
            new EventTypeAdmission(new AdmitAllEventTypeAdmissionSource()),
            NullLogger<IngestEventBatchCommandHandler>.Instance);

    [Fact]
    public async Task The_same_identifier_in_two_fabs_in_one_batch_is_stored_once_for_each_fab()
    {
        var identifier = EventIdentifier.New();
        InMemoryEventRepository repository = new();

        var ingestEventBatchCommand = new IngestEventBatchCommand(
            [BuildEnvelope(Munich, identifier), BuildEnvelope(Dresden, identifier)]);

        var result = await Handler(repository).HandleAsync(ingestEventBatchCommand, CancellationToken.None);

        result.Refused.ShouldBeEmpty();
        repository.Events.Count.ShouldBe(2);
        repository.Events.Count(stored => stored.Fab == Munich && stored.Id == identifier).ShouldBe(1);
        repository.Events.Count(stored => stored.Fab == Dresden && stored.Id == identifier).ShouldBe(1);
    }

    [Fact]
    public async Task An_identifier_already_stored_for_one_fab_is_still_stored_for_another_in_a_later_batch()
    {
        var identifier = EventIdentifier.New();
        InMemoryEventRepository repository = new();

        await Handler(repository).HandleAsync(
            new IngestEventBatchCommand([BuildEnvelope(Munich, identifier)]),
            CancellationToken.None);

        var laterBatchCommand = new IngestEventBatchCommand(
            [BuildEnvelope(Munich, identifier), BuildEnvelope(Dresden, identifier)]);

        await Handler(repository).HandleAsync(laterBatchCommand, CancellationToken.None);

        repository.Events.Count.ShouldBe(2);
        repository.Events.Count(stored => stored.Fab == Munich && stored.Id == identifier).ShouldBe(1);
        repository.Events.Count(stored => stored.Fab == Dresden && stored.Id == identifier).ShouldBe(1);
    }

    [Fact]
    public async Task A_duplicate_within_one_fab_is_stored_once_even_when_another_fab_shares_its_identifier()
    {
        var identifier = EventIdentifier.New();
        InMemoryEventRepository repository = new();

        var ingestEventBatchCommand = new IngestEventBatchCommand(
        [
            BuildEnvelope(Munich, identifier),
            BuildEnvelope(Dresden, identifier),
            BuildEnvelope(Munich, identifier),
        ]);

        await Handler(repository).HandleAsync(ingestEventBatchCommand, CancellationToken.None);

        repository.Events.Count(stored => stored.Fab == Munich && stored.Id == identifier).ShouldBe(1);
        repository.Events.Count(stored => stored.Fab == Dresden && stored.Id == identifier).ShouldBe(1);
    }

    [Fact]
    public async Task A_refusal_in_one_fab_does_not_stop_another_fab_storing_the_same_identifier()
    {
        var identifier = EventIdentifier.New();
        InMemoryEventRepository repository = new();

        var ingestEventBatchCommand = new IngestEventBatchCommand(
        [
            BuildEnvelope(Munich, identifier, Now.AddDays(30)),
            BuildEnvelope(Dresden, identifier),
        ]);

        var result = await Handler(repository).HandleAsync(ingestEventBatchCommand, CancellationToken.None);

        var stored = repository.Events.ShouldHaveSingleItem();
        stored.Fab.ShouldBe(Dresden);
        stored.Id.ShouldBe(identifier);
        var refused = result.Refused.ShouldHaveSingleItem();
        refused.Envelope.Fab.ShouldBe(Munich);
        refused.Reason.ShouldBeOfType<IngestEventError.OccurredAtTooFarInFuture>();
    }
}
