using SmartSentinelEye.EventIngestion.Application.Ingress;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.EventIngestion.Infrastructure.Ingress;
using SmartSentinelEye.EventIngestion.Infrastructure.Tests.Fakes;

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
        DateTimeOffset? occurredAt = null,
        string device = "station-4") =>
        new(
            new EventEnvelope(
                identifier,
                fab,
                Source.Plc,
                DeviceIdentifier.From(device),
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

    [Fact]
    public async Task One_fabs_success_is_not_counted_as_the_recovery_of_another_fabs_event_with_the_same_identifier()
    {
        var identifier = EventIdentifier.New();
        RecordingCompletion munich = new();
        RecordingCompletion dresden = new();
        RecordingLogger<PersistenceLoopHostedService> logger = new();
        Harness harness = new(
            FabDelivery(DresdenFab, identifier, dresden),
            FabDelivery(MunichFab, identifier, munich))
        {
            PoisonPayload = "dresden",
            Logger = logger,
        };

        await harness.RunUntilAsync(() => munich.Stored == 1 && dresden.Abandoned == 1, FabScopedTimeout);

        dresden.Abandoned.ShouldBe(1);
        logger.Entries.ShouldNotContain(
            entry => entry.Message.StartsWith("Ingest recovered", StringComparison.Ordinal),
            "munich's event never failed and dresden's was never stored");
    }

    [Fact]
    public async Task Refused_duplicates_in_one_batch_are_not_progress_and_do_not_hold_the_backoff_down()
    {
        Harness harness = new()
        {
            ChannelOverride = new FailingEventThenRefusedDuplicates(),
            PoisonPayload = "dresden",
            Window = TimeSpan.FromMinutes(1),
            Backoff = TimeSpan.FromMilliseconds(5),
            MaximumBackoff = TimeSpan.FromSeconds(30),
        };

        await harness.RunUntilAsync(() => harness.Attempts > 40, TimeSpan.FromSeconds(2));

        harness.Attempts.ShouldBeGreaterThan(4, "the loop must have been retrying for the upper bound to mean anything");
        harness.Attempts.ShouldBeLessThan(40, "nothing is being stored, so each wait must be twice the last");
    }

    private sealed class FailingEventThenRefusedDuplicates : IIngestChannel
    {
        public int CurrentDepth => 0;

        public ValueTask WriteAsync(IngestDelivery delivery, CancellationToken cancellationToken) => ValueTask.CompletedTask;

        public async Task<bool> WaitForArrivalAsync(CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return false;
        }

        public Task<IReadOnlyList<IngestDelivery>> ReadBatchAsync(int maximum, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<IngestDelivery>>(
                [FabDelivery(DresdenFab, EventIdentifier.New(), new RecordingCompletion())]);

        public IReadOnlyList<IngestDelivery> TakeAvailable(int maximum)
        {
            var identifier = EventIdentifier.New();
            return
            [
                FabDelivery(MunichFab, identifier, new RecordingCompletion(), Now.AddDays(30)),
                FabDelivery(MunichFab, identifier, new RecordingCompletion(), Now.AddDays(30)),
            ];
        }
    }
}
