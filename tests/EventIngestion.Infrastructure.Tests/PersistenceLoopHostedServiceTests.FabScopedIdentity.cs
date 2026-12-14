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

    [Fact]
    public async Task A_refusal_of_one_identifier_in_a_fab_leaves_that_fabs_other_identifier_stored()
    {
        var healthy = EventIdentifier.New();
        var skewed = EventIdentifier.New();
        RecordingCompletion healthyCompletion = new();
        RecordingCompletion skewedCompletion = new();
        Harness harness = new(
            FabDelivery(MunichFab, healthy, healthyCompletion),
            FabDelivery(MunichFab, skewed, skewedCompletion, Now.AddDays(30)))
        {
            Window = TimeSpan.FromMinutes(1),
        };

        await harness.RunUntilAsync(
            () => healthyCompletion.Stored + healthyCompletion.Abandoned >= 1 && skewedCompletion.Abandoned == 1,
            FabScopedTimeout);

        healthyCompletion.Stored.ShouldBe(1);
        healthyCompletion.Abandoned.ShouldBe(0);
        skewedCompletion.Stored.ShouldBe(0);
        harness.StoredEvents.ShouldHaveSingleItem().Id.ShouldBe(healthy);
        var deadLetter = harness.DeadLetters.ShouldHaveSingleItem();
        deadLetter.Fab.ShouldBe(MunichFab);
        deadLetter.Error.Value.ShouldContain("EVENT_OCCURRED_AT_TOO_FAR_IN_FUTURE");
    }
}
