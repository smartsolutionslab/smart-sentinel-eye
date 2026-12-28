using System.Diagnostics.Metrics;
using System.Globalization;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.ServiceDefaults.Tests;

public class SceneSwitchLatencyTests
{
    private static readonly DateTimeOffset Now =
        DateTimeOffset.Parse("2026-12-28T12:00:00Z", CultureInfo.InvariantCulture);

    [Fact]
    public void A_scene_switch_is_recorded_as_its_own_series_without_a_budget()
    {
        var measurement = Record(Now.AddMilliseconds(-180)).ShouldHaveSingleItem();

        measurement.Instrument.ShouldBe(
            "sse.latency.scene_switch.duration", "a scene switch is not a leg of the latency budget (ADR-0157)");
        measurement.Milliseconds.ShouldBe(180, tolerance: 1);
        measurement.Tags.ShouldBeEmpty();
    }

    [Fact]
    public void A_switch_no_event_caused_is_not_recorded() => Record(null).ShouldBeEmpty();

    [Fact]
    public void A_stepped_clock_is_not_a_fast_switch() => Record(Now.AddSeconds(5)).ShouldBeEmpty();

    [Fact]
    public void An_absurdly_long_time_is_not_recorded() => Record(Now.AddMinutes(-5)).ShouldBeEmpty();

    private static List<Measurement> Record(DateTimeOffset? rootIngestedAt)
    {
        List<Measurement> measurements = [];
        // The meter is process-wide and other classes record in parallel; measurements arrive on the recording thread.
        var thread = Environment.CurrentManagedThreadId;
        using MeterListener listener = new()
        {
            InstrumentPublished = (instrument, active) =>
            {
                if (instrument.Meter.Name == LatencyBudget.MeterName)
                {
                    active.EnableMeasurementEvents(instrument);
                }
            },
        };
        listener.SetMeasurementEventCallback<double>((instrument, milliseconds, tags, _) =>
        {
            if (Environment.CurrentManagedThreadId == thread)
            {
                measurements.Add(new Measurement(instrument.Name, milliseconds, [.. tags.ToArray().Select(tag => tag.Key)]));
            }
        });
        listener.Start();

        new SceneSwitchLatency(new FixedClock(Now)).RecordEventToSceneSwitch(rootIngestedAt);

        return measurements;
    }

    private sealed record Measurement(string Instrument, double Milliseconds, IReadOnlyList<string> Tags);

    private sealed class FixedClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow { get; } = now;
    }
}
