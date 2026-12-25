namespace SmartSentinelEye.AuditObservability.Application.Tests.Fakes;

/// <summary>Records every wait a timer is asked for, and lets each one elapse after a few milliseconds.</summary>
public sealed class QuickTimeProvider : TimeProvider
{
    private static readonly TimeSpan Elapsed = TimeSpan.FromMilliseconds(20);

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

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        Record(dueTime);
        return new QuickTimer(this, System.CreateTimer(callback, state, Elapsed, Elapsed));
    }

    private void Record(TimeSpan wait)
    {
        lock (gate)
        {
            waits.Add(wait);
        }
    }

    private sealed class QuickTimer(QuickTimeProvider owner, ITimer inner) : ITimer
    {
        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            if (dueTime == Timeout.InfiniteTimeSpan)
            {
                return inner.Change(dueTime, period);
            }

            owner.Record(dueTime);
            return inner.Change(Elapsed, Elapsed);
        }

        public void Dispose() => inner.Dispose();

        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }
}
