using Microsoft.Extensions.Logging;
using Npgsql;
using SmartSentinelEye.EventIngestion.Application.Ingress;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.EventIngestion.Infrastructure.Ingress;
using SmartSentinelEye.EventIngestion.Infrastructure.Tests.Fakes;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Tests;

public partial class PersistenceLoopHostedServiceTests
{
    private static readonly PostgresException NoPartition = new(
        "no partition of relation \"events\" found for row", "ERROR", "ERROR", PostgresErrorCodes.CheckViolation);

    [Fact]
    public async Task An_event_of_a_fab_without_storage_is_recorded_and_released_at_once()
    {
        RecordingCompletion completion = new();
        RecordingLogger<PersistenceLoopHostedService> logger = new();
        var harness = DresdenWithoutStorage(
            new ScriptedBatches([FabDelivery(DresdenFab, EventIdentifier.New(), completion)]), logger);

        await harness.RunUntilAsync(() => completion.Abandoned == 1, FabScopedTimeout);

        completion.Abandoned.ShouldBe(1, "nothing will store it, so waiting only holds up the other fabs");
        harness.SavedDeadLetters.ShouldHaveSingleItem().Error.Value.ShouldContain("no storage for fab dresden");
        logger.Entries.Where(entry => entry.Level == LogLevel.Error)
            .ShouldAllBe(entry => !entry.Message.Contains("retried", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_fab_without_storage_cannot_stop_another_fabs_events()
    {
        RecordingCompletion healthy = new();
        BoundedIngestChannel channel = new(capacity: PersistenceLoopHostedService.MaximumCarried * 2);
        for (var sent = 0; sent < PersistenceLoopHostedService.MaximumCarried; sent++)
        {
            await channel.WriteAsync(
                FabDelivery(
                    DresdenFab, EventIdentifier.New(), new RecordingCompletion(), device: $"station-{sent % 20}"),
                CancellationToken.None);
        }

        await channel.WriteAsync(
            FabDelivery(MunichFab, EventIdentifier.New(), healthy), CancellationToken.None);
        var harness = DresdenWithoutStorage(channel);

        await harness.RunUntilAsync(() => healthy.Stored == 1, FabScopedTimeout);

        healthy.Stored.ShouldBe(1, "dresden's missing storage paused munich");
    }

    [Fact]
    public async Task A_fab_without_storage_does_not_break_up_another_fabs_batches()
    {
        RecordingCompletion[] munich = [new(), new(), new()];
        var harness = DresdenWithoutStorage(new ScriptedBatches(
            [FabDelivery(DresdenFab, EventIdentifier.New(), new RecordingCompletion())],
            [
                FabDelivery(DresdenFab, EventIdentifier.New(), new RecordingCompletion()),
                .. munich.Select(completion => FabDelivery(MunichFab, EventIdentifier.New(), completion)),
            ]));

        await harness.RunUntilAsync(() => munich.All(completion => completion.Stored == 1), FabScopedTimeout);

        harness.SaveSizes.ShouldBe([3], "munich's three events belong in one save");
    }

    [Fact]
    public async Task A_fab_without_storage_costs_one_attempt_per_batch_not_one_per_event()
    {
        RecordingCompletion[] dresden = [.. Enumerable.Range(0, 50).Select(_ => new RecordingCompletion())];
        RecordingCompletion munich = new();
        var harness = DresdenWithoutStorage(new ScriptedBatches(
            [
                .. dresden.Select(completion => FabDelivery(DresdenFab, EventIdentifier.New(), completion)),
                FabDelivery(MunichFab, EventIdentifier.New(), munich),
            ]));

        await harness.RunUntilAsync(
            () => munich.Stored == 1 && dresden.All(completion => completion.Abandoned == 1), FabScopedTimeout);

        harness.SavedDeadLetters.Count.ShouldBe(50);
        harness.Attempts.ShouldBe(3, "both fabs together, then each fab once");
    }

    [Fact]
    public async Task An_event_delivered_twice_in_one_batch_is_recorded_once_without_storage()
    {
        var identifier = EventIdentifier.New();
        RecordingCompletion first = new();
        RecordingCompletion second = new();
        var harness = DresdenWithoutStorage(new ScriptedBatches(
            [FabDelivery(DresdenFab, identifier, first), FabDelivery(DresdenFab, identifier, second)]));

        await harness.RunUntilAsync(() => first.Abandoned + second.Abandoned == 2, FabScopedTimeout);

        harness.SavedDeadLetters.ShouldHaveSingleItem();
        second.Abandoned.ShouldBe(1);
    }

    [Fact]
    public async Task A_fabs_events_are_stored_again_once_it_has_storage()
    {
        RecordingCompletion before = new();
        RecordingCompletion after = new();
        Harness harness = new()
        {
            ChannelOverride = new ScriptedBatches(
                [FabDelivery(DresdenFab, EventIdentifier.New(), before)],
                [FabDelivery(DresdenFab, EventIdentifier.New(), after)]),
            SaveFailures = [NoPartition],
            Window = TimeSpan.FromMinutes(5),
        };

        await harness.RunUntilAsync(() => after.Stored == 1, FabScopedTimeout);

        before.Abandoned.ShouldBe(1);
        after.Stored.ShouldBe(1);
    }

    [Fact]
    public async Task An_event_without_storage_is_kept_until_it_is_on_the_record()
    {
        RecordingCompletion completion = new();
        Harness harness = new()
        {
            ChannelOverride = new ScriptedBatches([FabDelivery(DresdenFab, EventIdentifier.New(), completion)]),
            PoisonPayload = "dresden",
            PoisonFailure = NoPartition,
            DeadLetterSaveFailures = [new InvalidOperationException("storage is away")],
            Window = TimeSpan.FromMinutes(5),
        };

        await harness.RunUntilAsync(() => completion.Abandoned == 1, FabScopedTimeout);

        completion.Abandoned.ShouldBe(1);
        harness.DeadLetters.Count.ShouldBe(2, "the first attempt to record it failed");
        harness.SavedDeadLetters.ShouldHaveSingleItem();
    }

    private static Harness DresdenWithoutStorage(
        IIngestChannel channel, ILogger<PersistenceLoopHostedService>? logger = null) => new()
        {
            ChannelOverride = channel,
            PoisonPayload = "dresden",
            PoisonFailure = NoPartition,
            Window = TimeSpan.FromMinutes(5),
            Logger = logger,
        };

    /// <summary>Hands over each batch whole, which a real channel does not promise.</summary>
    private sealed class ScriptedBatches(params IngestDelivery[][] batches) : IIngestChannel
    {
        private readonly Queue<IngestDelivery[]> waiting = new(batches);

        public int CurrentDepth => 0;

        public ValueTask WriteAsync(IngestDelivery delivery, CancellationToken cancellationToken) => ValueTask.CompletedTask;

        public async Task<IReadOnlyList<IngestDelivery>> ReadBatchAsync(int maximum, CancellationToken cancellationToken)
        {
            await WaitForArrivalAsync(cancellationToken);
            return TakeAvailable(maximum);
        }

        public async Task<bool> WaitForArrivalAsync(CancellationToken cancellationToken)
        {
            if (waiting.Count == 0)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            return true;
        }

        public IReadOnlyList<IngestDelivery> TakeAvailable(int maximum) =>
            waiting.TryDequeue(out var batch) ? batch : [];
    }
}
