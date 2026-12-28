namespace SmartSentinelEye.EventIngestion.Infrastructure.Tests;

public partial class PersistenceLoopHostedServiceTests
{
    private static readonly TimeSpan LongPause = TimeSpan.FromMinutes(5);

    [Fact]
    public async Task A_save_that_never_returns_counts_as_a_standstill()
    {
        Harness harness = new(Delivery("a", new RecordingCompletion())) { BlockSaveUntilStopped = true };

        await harness.RunUntilAsync(() => StandsStill(harness));

        harness.Progress.NothingReleasedFor.ShouldBeGreaterThanOrEqualTo(LongPause);
    }

    [Fact]
    public async Task Events_that_all_fail_to_store_count_as_a_standstill()
    {
        Harness harness = new(Delivery("a", new RecordingCompletion()))
        {
            FailuresBeforeSuccess = int.MaxValue,
            Window = TimeSpan.FromHours(1),
        };

        await harness.RunUntilAsync(() => StandsStill(harness));

        harness.Progress.NothingReleasedFor.ShouldBeGreaterThanOrEqualTo(LongPause);
    }

    [Fact]
    public async Task A_quiet_plant_is_no_standstill()
    {
        RecordingCompletion completion = new();
        Harness harness = new(Delivery("a", completion));
        var idle = TimeSpan.MaxValue;

        await harness.RunUntilAsync(() =>
        {
            if (completion.Stored == 0)
            {
                return false;
            }

            harness.Time.Advance(LongPause);
            idle = harness.Progress.NothingReleasedFor;
            return idle == TimeSpan.Zero;
        });

        idle.ShouldBe(TimeSpan.Zero);
    }

    private static bool StandsStill(Harness harness)
    {
        harness.Time.Advance(LongPause);
        return harness.Progress.NothingReleasedFor >= LongPause;
    }
}
