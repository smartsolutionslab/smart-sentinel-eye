using System.Diagnostics.Metrics;
using Microsoft.Extensions.Logging;
using SmartSentinelEye.ServiceDefaults.Tests.Fakes;

namespace SmartSentinelEye.ServiceDefaults.Tests;

public sealed class QueueBacklogWatchTests : IDisposable
{
    private const string Queue = "system-variables.probe";

    private readonly SteppedClock clock = new();
    private readonly CapturingLogger<QueueBacklogWatch> logger = new();
    private readonly QueueBacklogWatch watch;
    private Func<Task<IReadOnlyDictionary<string, long>>> broker = () => Depths(0);

    public QueueBacklogWatchTests() => watch = new QueueBacklogWatch(_ => broker(), clock, logger);

    public void Dispose() => watch.Dispose();

    [Fact]
    public async Task A_queue_that_is_long_at_two_readings_in_a_row_is_warned_about_with_its_name_and_depth()
    {
        await MeasureAsync(QueueBacklogWatch.ConcerningDepth);
        Messages(LogLevel.Warning).ShouldBeEmpty("one long reading is a burst, not a backlog");

        await MeasureAsync(3_200);

        var warning = Messages(LogLevel.Warning).ShouldHaveSingleItem();
        warning.ShouldContain(Queue);
        warning.ShouldContain("3200");
    }

    [Fact]
    public async Task Bursts_that_drain_between_readings_are_not_warned_about()
    {
        foreach (var depth in new long[] { 5_000, 0, 5_000, QueueBacklogWatch.ConcerningDepth - 1, 5_000 })
        {
            await MeasureAsync(depth);
        }

        logger.Entries.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_lasting_backlog_repeats_its_warning_every_five_minutes_only()
    {
        await MeasureAsync(5_000);
        await MeasureAsync(5_000);

        var readings = QueueBacklogWatch.RepeatWarningAfter / QueueBacklogWatch.Interval;
        for (var reading = 1; reading < readings; reading++)
        {
            await MeasureAsync(5_000);
        }

        Messages(LogLevel.Warning).Count.ShouldBe(1);

        await MeasureAsync(5_000);
        Messages(LogLevel.Warning).Count.ShouldBe(2);
    }

    [Fact]
    public async Task A_drained_backlog_is_reported_once_and_a_new_one_warns_again()
    {
        await MeasureAsync(5_000);
        await MeasureAsync(5_000);
        await MeasureAsync(3);
        await MeasureAsync(0);

        Messages(LogLevel.Information).ShouldHaveSingleItem().ShouldContain(Queue);

        await MeasureAsync(5_000);
        await MeasureAsync(5_000);
        Messages(LogLevel.Warning).Count.ShouldBe(2);
    }

    [Fact]
    public async Task Queues_are_judged_separately()
    {
        broker = () => Task.FromResult<IReadOnlyDictionary<string, long>>(
            new Dictionary<string, long> { ["quiet"] = 2, [Queue] = 5_000 });

        await StepAsync();
        await StepAsync();

        Messages(LogLevel.Warning).ShouldHaveSingleItem().ShouldContain(Queue);
    }

    [Fact]
    public async Task An_unreadable_broker_is_reported_once_per_outage_and_does_not_stop_the_measurement()
    {
        broker = () => throw new InvalidOperationException("broker away");
        await StepAsync();
        await StepAsync();
        Messages(LogLevel.Warning).Count.ShouldBe(1);

        await MeasureAsync(0);
        broker = () => throw new InvalidOperationException("broker away again");
        await StepAsync();

        Messages(LogLevel.Warning).Count.ShouldBe(2);
    }

    [Fact]
    public async Task The_gauge_shows_each_queue_and_nothing_while_the_depth_cannot_be_read()
    {
        List<(long Depth, string? Queue)> seen = [];
        using MeterListener listener = new();
        listener.InstrumentPublished = (instrument, self) =>
        {
            if (string.Equals(instrument.Meter.Name, QueueBacklogWatch.MeterName, StringComparison.Ordinal))
            {
                self.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((_, depth, tags, _) => seen.Add((depth, tags[0].Value as string)));
        listener.Start();

        // A name of its own: other tests' watches publish on the same meter name.
        const string observed = "only-this-test";
        broker = () => Task.FromResult<IReadOnlyDictionary<string, long>>(new Dictionary<string, long> { [observed] = 7 });
        await StepAsync();
        listener.RecordObservableInstruments();

        seen.ShouldContain((7, observed));

        seen.Clear();
        broker = () => throw new InvalidOperationException("broker away");
        await StepAsync();
        listener.RecordObservableInstruments();

        seen.ShouldNotContain(reading => reading.Queue == observed);
    }

    private static Task<IReadOnlyDictionary<string, long>> Depths(long depth) =>
        Task.FromResult<IReadOnlyDictionary<string, long>>(new Dictionary<string, long> { [Queue] = depth });

    private Task MeasureAsync(long depth)
    {
        broker = () => Depths(depth);
        return StepAsync();
    }

    private async Task StepAsync()
    {
        clock.Now += QueueBacklogWatch.Interval;
        await watch.MeasureAsync(CancellationToken.None);
    }

    private List<string> Messages(LogLevel level) =>
        logger.Entries.Where(entry => entry.Level == level).Select(entry => entry.Message).ToList();

    private sealed class SteppedClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
