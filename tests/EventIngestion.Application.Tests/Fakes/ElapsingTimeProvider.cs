namespace SmartSentinelEye.EventIngestion.Application.Tests.Fakes;

/// <summary>A fixed clock that notes every wait it is asked for and lets it elapse at once.</summary>
public sealed class ElapsingTimeProvider(DateTimeOffset now) : TimeProvider
{
    private readonly Lock gate = new();
    private readonly List<TimeSpan> waits = [];

    public IReadOnlyList<TimeSpan> Waits
    {
        get
        {
            lock (gate)
            {
                return [.. waits];
            }
        }
    }

    public override DateTimeOffset GetUtcNow() => now;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        lock (gate)
        {
            waits.Add(dueTime);
        }

        return System.CreateTimer(callback, state, TimeSpan.FromMilliseconds(5), Timeout.InfiniteTimeSpan);
    }
}
