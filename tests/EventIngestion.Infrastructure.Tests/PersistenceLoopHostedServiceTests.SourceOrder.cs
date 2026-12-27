using System.Diagnostics;
using SmartSentinelEye.EventIngestion.Application.Ingress;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.EventIngestion.Infrastructure.Ingress;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Tests;

public partial class PersistenceLoopHostedServiceTests
{
    [Fact]
    public async Task Events_from_one_device_are_stored_in_the_order_they_arrived_after_a_short_storage_outage()
    {
        var earlier = FabDelivery(MunichFab, EventIdentifier.New(), new RecordingCompletion());
        var later = FabDelivery(MunichFab, EventIdentifier.New(), new RecordingCompletion());
        BoundedIngestChannel channel = new(capacity: 10);
        await channel.WriteAsync(earlier, CancellationToken.None);

        // The batch and the single attempt for the earlier event both fall in the outage; storage is back after that.
        Harness harness = new()
        {
            ChannelOverride = channel,
            FailuresBeforeSuccess = 2,
            Backoff = TimeSpan.FromSeconds(1),
            Window = TimeSpan.FromMinutes(5),
        };

        await harness.RunUntilAsync(
            () => harness.StoredEvents.Count == 2,
            FabScopedTimeout,
            onStarted: async () =>
            {
                while (harness.Attempts < 2)
                {
                    await Task.Delay(10, CancellationToken.None);
                }

                await channel.WriteAsync(later, CancellationToken.None);
            });

        harness.StoredEvents.Select(@event => @event.Id).ShouldBe(
            [earlier.Envelope.Identifier, later.Envelope.Identifier],
            "the device's older event was stored, and so published to the rules, after its newer one");
    }

    [Fact]
    public async Task A_devices_later_event_waits_for_its_failing_one_until_that_is_given_up()
    {
        RecordingCompletion poison = new();
        RecordingCompletion later = new();
        Harness harness = new(Delivery("poison", poison), Delivery("later", later)) { PoisonPayload = "poison" };
        var givenUpFirst = false;
        later.OnStored = () => givenUpFirst = poison.Abandoned == 1;

        await harness.RunUntilAsync(() => later.Stored == 1);

        later.Stored.ShouldBe(1);
        givenUpFirst.ShouldBeTrue("the later event was stored while the earlier one could still have been");
    }

    [Fact]
    public async Task Events_waiting_behind_each_other_share_one_retry_window()
    {
        var window = TimeSpan.FromSeconds(1);
        var completions = Enumerable.Range(0, 6).Select(_ => new RecordingCompletion()).ToArray();
        Harness harness = new([.. completions.Select(completion => Delivery("poison", completion))])
        {
            PoisonPayload = "poison",
            Window = window,
        };

        var started = Stopwatch.GetTimestamp();
        await harness.RunUntilAsync(() => completions.All(completion => completion.Abandoned == 1));

        completions.ShouldAllBe(completion => completion.Abandoned == 1);
        Stopwatch.GetElapsedTime(started).ShouldBeLessThan(window * 3, "each event waited out a window of its own");
    }

    [Fact]
    public async Task A_busy_devices_events_stop_waiting_once_too_many_do()
    {
        RecordingCompletion poison = new();
        var later = Enumerable.Range(0, PersistenceLoopHostedService.MaximumWaitingPerDevice)
            .Select(_ => new RecordingCompletion())
            .ToArray();
        Harness harness = new([Delivery("poison", poison), .. later.Select(completion => Delivery("later", completion))])
        {
            PoisonPayload = "poison",
            Window = TimeSpan.FromMinutes(5),
        };

        await harness.RunUntilAsync(() => later.All(completion => completion.Stored == 1));

        later.ShouldAllBe(completion => completion.Stored == 1);
        poison.Abandoned.ShouldBe(0);
    }
}
