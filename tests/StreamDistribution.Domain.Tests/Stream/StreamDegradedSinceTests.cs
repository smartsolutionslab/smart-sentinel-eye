using System.Globalization;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.StreamDistribution.Domain.Stream;
using SmartSentinelEye.StreamDistribution.Domain.Tests.Stream.Builders;
using StreamAggregate = SmartSentinelEye.StreamDistribution.Domain.Stream.Stream;

namespace SmartSentinelEye.StreamDistribution.Domain.Tests.Stream;

public class StreamDegradedSinceTests
{
    private static readonly DateTimeOffset Entered =
        DateTimeOffset.Parse("2026-12-01T10:00:00Z", CultureInfo.InvariantCulture);

    private static readonly StreamError Error = StreamError.From("no frames");

    [Fact]
    public void A_stream_that_was_never_degraded_has_no_degraded_since()
    {
        var stream = new StreamBuilder().Build();

        stream.DegradedSince.ShouldBeNull();
    }

    [Fact]
    public void Entering_degraded_records_the_moment_it_happened()
    {
        var stream = new StreamBuilder().Build();

        stream.ReportDegraded(Error, Clock(Entered));

        stream.DegradedSince.ShouldBe(DegradedSince.From(Entered));
    }

    [Fact]
    public void Staying_degraded_keeps_the_moment_it_entered()
    {
        var stream = new StreamBuilder().Build();
        stream.ReportDegraded(Error, Clock(Entered));

        stream.ReportDegraded(Error, Clock(Entered.AddMinutes(3)));

        stream.DegradedSince.ShouldBe(DegradedSince.From(Entered));
    }

    [Fact]
    public void A_degraded_stream_without_a_recorded_moment_starts_it_at_the_next_report()
    {
        var stream = DegradedWithoutAMoment();

        stream.ReportDegraded(Error, Clock(Entered));

        stream.DegradedSince.ShouldBe(DegradedSince.From(Entered));
    }

    [Fact]
    public void Recovering_clears_it_and_a_second_degradation_starts_a_fresh_window()
    {
        var stream = new StreamBuilder().Build();
        stream.ReportDegraded(Error, Clock(Entered));

        stream.ReportHealthy(TranscodeMode.Passthrough, Clock(Entered.AddMinutes(1)));
        var clearedByRecovery = stream.DegradedSince;
        stream.ReportDegraded(Error, Clock(Entered.AddMinutes(2)));

        clearedByRecovery.ShouldBeNull();
        stream.DegradedSince.ShouldBe(DegradedSince.From(Entered.AddMinutes(2)));
    }

    [Fact]
    public void Going_offline_clears_it()
    {
        var stream = new StreamBuilder().Build();
        stream.ReportDegraded(Error, Clock(Entered));

        stream.ReportOffline(Error, Clock(Entered.AddMinutes(5)));

        stream.DegradedSince.ShouldBeNull();
    }

    [Fact]
    public void Retiring_a_degraded_stream_clears_it()
    {
        var stream = new StreamBuilder().Build();
        stream.ReportDegraded(Error, Clock(Entered));

        stream.Retire(Clock(Entered.AddMinutes(1)));

        stream.DegradedSince.ShouldBeNull();
    }

    [Fact]
    public void The_moment_is_normalized_to_utc()
    {
        DegradedSince.From(Entered.ToOffset(TimeSpan.FromHours(2))).Value.Offset.ShouldBe(TimeSpan.Zero);
    }

    // A row that was Degraded before the column existed reads back null; the only way to make one is to clear it.
    private static StreamAggregate DegradedWithoutAMoment()
    {
        var stream = new StreamBuilder().Build();
        stream.ReportDegraded(Error, Clock(Entered));
        typeof(StreamAggregate).GetProperty(nameof(StreamAggregate.DegradedSince))!.SetValue(stream, null);
        return stream;
    }

    private static FixedClock Clock(DateTimeOffset moment) => new(moment);

    private sealed class FixedClock(DateTimeOffset moment) : IClock
    {
        public DateTimeOffset UtcNow => moment;
    }
}
