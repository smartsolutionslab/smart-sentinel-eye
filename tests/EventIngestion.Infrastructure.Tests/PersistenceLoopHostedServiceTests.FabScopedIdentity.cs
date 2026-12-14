using SmartSentinelEye.EventIngestion.Application.Ingress;
using SmartSentinelEye.EventIngestion.Domain.Event;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Tests;

public partial class PersistenceLoopHostedServiceTests
{
    private static readonly TimeSpan FabScopedTimeout = TimeSpan.FromSeconds(5);

    private static readonly FabIdentifier MunichFab = FabIdentifier.From("munich");

    private static readonly FabIdentifier DresdenFab = FabIdentifier.From("dresden");

    private static IngestDelivery FabDelivery(
        FabIdentifier fab,
        EventIdentifier identifier,
        IIngestCompletion completion,
        DateTimeOffset? occurredAt = null) =>
        new(
            new EventEnvelope(
                identifier,
                fab,
                Source.Plc,
                DeviceIdentifier.From("station-4"),
                Kind.From("PlcCycleStart"),
                OccurredAt.From(occurredAt ?? Now),
                Payload.From("{\"marker\":\"" + fab.Value + "\"}")),
            completion);

    [Fact]
    public async Task Two_fabs_sharing_an_identifier_in_one_batch_are_both_stored_before_either_is_acknowledged()
    {
        var identifier = EventIdentifier.New();
        RecordingCompletion munich = new();
        RecordingCompletion dresden = new();
        Harness harness = new(
            FabDelivery(MunichFab, identifier, munich),
            FabDelivery(DresdenFab, identifier, dresden))
        {
            Window = TimeSpan.FromMinutes(1),
        };

        await harness.RunUntilAsync(() => munich.Stored == 1 && dresden.Stored == 1, FabScopedTimeout);

        harness.DeadLetters.ShouldBeEmpty();
        harness.StoredEvents.Count.ShouldBe(2);
        harness.StoredEvents.Count(stored => stored.Fab == MunichFab && stored.Id == identifier).ShouldBe(1);
        harness.StoredEvents.Count(stored => stored.Fab == DresdenFab && stored.Id == identifier).ShouldBe(1);
    }

    [Fact]
    public async Task A_refusal_in_one_fab_is_not_recorded_against_another_fabs_delivery_of_the_same_identifier()
    {
        var identifier = EventIdentifier.New();
        RecordingCompletion munich = new();
        RecordingCompletion dresden = new();
        Harness harness = new(
            FabDelivery(MunichFab, identifier, munich, Now.AddDays(30)),
            FabDelivery(DresdenFab, identifier, dresden))
        {
            Window = TimeSpan.FromMinutes(1),
        };

        await harness.RunUntilAsync(
            () => munich.Abandoned == 1 && dresden.Stored + dresden.Abandoned >= 1,
            FabScopedTimeout);

        dresden.Stored.ShouldBe(1);
        dresden.Abandoned.ShouldBe(0);
        harness.DeadLetters.ShouldHaveSingleItem().Fab.ShouldBe(MunichFab);
        var stored = harness.StoredEvents.ShouldHaveSingleItem();
        stored.Fab.ShouldBe(DresdenFab);
        stored.Id.ShouldBe(identifier);
    }
}
