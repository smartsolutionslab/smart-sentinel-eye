namespace SmartSentinelEye.StreamDistribution.Infrastructure.Tests.Fakes;

/// <summary>
/// A clock whose wall time can step apart from its monotonic timestamp: <see cref="Advance"/> moves both, as time
/// passing does; <see cref="StepWallClock"/> moves only <see cref="GetUtcNow"/>, as an NTP or operator adjustment
/// does. Its timers are real ones; for timers a test drives there is <c>Tests.Common</c>'s <c>ManualTimeProvider</c>.
/// </summary>
internal sealed class SteppableTimeProvider(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset now = start;
    private long timestamp;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override DateTimeOffset GetUtcNow() => now;

    public override long GetTimestamp() => timestamp;

    public void Advance(TimeSpan delta)
    {
        now += delta;
        timestamp += delta.Ticks;
    }

    public void StepWallClock(TimeSpan delta) => now += delta;
}
