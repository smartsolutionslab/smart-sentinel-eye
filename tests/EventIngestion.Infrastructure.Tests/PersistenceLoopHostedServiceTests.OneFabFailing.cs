using SmartSentinelEye.EventIngestion.Application.Ingress;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.EventIngestion.Infrastructure.Ingress;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Tests;

public partial class PersistenceLoopHostedServiceTests
{
    private static readonly TimeSpan LongBackoff = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task An_event_arriving_during_the_backoff_is_stored_without_waiting_it_out()
    {
        RecordingCompletion healthy = new();
        BoundedIngestChannel channel = new(capacity: 10);
        await channel.WriteAsync(
            FabDelivery(DresdenFab, EventIdentifier.New(), new RecordingCompletion()), CancellationToken.None);
        Harness harness = new()
        {
            ChannelOverride = channel,
            PoisonPayload = "dresden",
            Backoff = LongBackoff,
            Window = TimeSpan.FromMinutes(5),
        };

        await harness.RunUntilAsync(
            () => healthy.Stored == 1,
            FabScopedTimeout,
            onStarted: async () =>
            {
                await ReachedAsync(() => harness.Attempts >= 2);
                await channel.WriteAsync(
                    FabDelivery(MunichFab, EventIdentifier.New(), healthy), CancellationToken.None);
            });

        healthy.Stored.ShouldBe(1, "munich's event sat out a wait that dresden's failure had earned");
    }

    [Fact]
    public async Task Arrivals_that_fail_as_well_do_not_bring_the_retry_forward()
    {
        const int Later = 20;
        BoundedIngestChannel channel = new(capacity: 50);
        await channel.WriteAsync(
            FabDelivery(DresdenFab, EventIdentifier.New(), new RecordingCompletion()), CancellationToken.None);
        Harness harness = new()
        {
            ChannelOverride = channel,
            PoisonPayload = "dresden",
            Backoff = LongBackoff,
            Window = TimeSpan.FromMinutes(5),
        };

        // One failed batch and one failed single each, and no second try of anything.
        const int OneTryEach = (1 + Later) * 2;
        await harness.RunUntilAsync(
            () => harness.Attempts >= OneTryEach,
            FabScopedTimeout,
            onStarted: async () =>
            {
                for (var sent = 0; sent < Later; sent++)
                {
                    await Task.Delay(20, CancellationToken.None);
                    await channel.WriteAsync(
                        FabDelivery(
                            DresdenFab, EventIdentifier.New(), new RecordingCompletion(), device: $"station-{sent}"),
                        CancellationToken.None);
                }

                await Task.Delay(300, CancellationToken.None);
            });

        harness.Attempts.ShouldBeInRange(Later, OneTryEach);
    }

    [Fact]
    public async Task A_failing_fabs_arrivals_do_not_break_up_another_fabs_batch()
    {
        RecordingCompletion first = new();
        RecordingCompletion second = new();
        RecordingCompletion third = new();
        Harness harness = new()
        {
            ChannelOverride = new FailingEventThen(
                FabDelivery(DresdenFab, EventIdentifier.New(), new RecordingCompletion()),
                FabDelivery(MunichFab, EventIdentifier.New(), first),
                FabDelivery(MunichFab, EventIdentifier.New(), second),
                FabDelivery(MunichFab, EventIdentifier.New(), third)),
            PoisonPayload = "dresden",
            Window = TimeSpan.FromMinutes(5),
        };

        await harness.RunUntilAsync(
            () => first.Stored + second.Stored + third.Stored == 3, FabScopedTimeout);

        harness.SaveSizes.ShouldBe([3], "munich's three events belong in one save");
    }

    private sealed class FailingEventThen(params IngestDelivery[] arrivals) : IIngestChannel
    {
        private IngestDelivery[] waiting = arrivals;

        public int CurrentDepth => 0;

        public ValueTask WriteAsync(IngestDelivery delivery, CancellationToken cancellationToken) => ValueTask.CompletedTask;

        public Task<IReadOnlyList<IngestDelivery>> ReadBatchAsync(int maximum, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<IngestDelivery>>(
                [FabDelivery(DresdenFab, EventIdentifier.New(), new RecordingCompletion())]);

        public async Task<bool> WaitForArrivalAsync(CancellationToken cancellationToken)
        {
            if (waiting.Length == 0)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            return true;
        }

        public IReadOnlyList<IngestDelivery> TakeAvailable(int maximum)
        {
            var taken = waiting;
            waiting = [];
            return taken;
        }
    }
}
