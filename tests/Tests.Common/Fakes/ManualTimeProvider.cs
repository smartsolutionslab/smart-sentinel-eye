namespace SmartSentinelEye.Tests.Common.Fakes;

/// <summary>
/// A clock a test drives, timers included. Code that waits on a <see cref="TimeProvider"/> can then be tested
/// without waiting: see that it has registered its timer, then move the time.
/// </summary>
public sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
{
    private static readonly TimeSpan StepDeadline = TimeSpan.FromSeconds(10);

    private readonly Lock gate = new();
    private readonly List<ScheduledTimer> timers = [];
    private DateTimeOffset now = start;

    // Replaced on every CreateTimer call, so a waiter wakes as soon as one more timer is registered.
    private TaskCompletionSource timerRegistered = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public override DateTimeOffset GetUtcNow()
    {
        lock (gate)
        {
            return now;
        }
    }

    // Elapsed times move with the clock, not with the machine's stopwatch.
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => GetUtcNow().UtcTicks;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        ScheduledTimer timer = new(callback, state, period);
        TaskCompletionSource signal;

        lock (gate)
        {
            timer.DueAt = now + dueTime;
            timers.Add(timer);
            signal = timerRegistered;
            timerRegistered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        signal.TrySetResult();
        return timer;
    }

    /// <summary>Timers created but not yet fired or disposed — i.e. a consumer currently awaiting one.</summary>
    public int PendingTimerCount
    {
        get
        {
            lock (gate)
            {
                return timers.Count(t => !t.Disposed && !t.Fired);
            }
        }
    }

    /// <summary>
    /// Waits until that many timers are pending at once. <c>false</c> when <paramref name="timeout"/>, in real
    /// time, runs out first.
    /// </summary>
    public async Task<bool> WaitForPendingTimersAsync(int count, TimeSpan timeout)
    {
        var deadline = DateTimeOffset.UtcNow + timeout;

        while (true)
        {
            Task signal;

            lock (gate)
            {
                if (timers.Count(t => !t.Disposed && !t.Fired) >= count)
                {
                    return true;
                }

                signal = timerRegistered.Task;
            }

            var remaining = deadline - DateTimeOffset.UtcNow;
            if (remaining <= TimeSpan.Zero)
            {
                return false;
            }

            await Task.WhenAny(signal, Task.Delay(remaining, TestContext.Current.CancellationToken));
        }
    }

    /// <summary>
    /// Moves the clock forward and fires every timer now due, earliest first, on the calling thread. A recurring
    /// timer fires once per period that has passed.
    /// </summary>
    public void Advance(TimeSpan delta)
    {
        DateTimeOffset target;
        lock (gate)
        {
            now += delta;
            target = now;
        }

        while (true)
        {
            ScheduledTimer? due;
            lock (gate)
            {
                due = timers
                    .Where(t => !t.Disposed && !t.Fired && t.DueAt <= target)
                    .OrderBy(t => t.DueAt)
                    .FirstOrDefault();

                if (due is null)
                {
                    return;
                }

                if (due.IsRecurring)
                {
                    due.DueAt += due.Period;
                }
                else
                {
                    due.Fired = true;
                }
            }

            due.InvokeCallback();
        }
    }

    /// <summary>
    /// Advances in steps, each one only once the code under test waits on a timer again, so that what it does in
    /// between takes no time. Ends early when <paramref name="done"/> holds.
    /// </summary>
    public async Task AdvanceInStepsAsync(TimeSpan total, TimeSpan step, Func<bool> done)
    {
        for (var passed = TimeSpan.Zero; passed < total; passed += step)
        {
            var deadline = DateTimeOffset.UtcNow + StepDeadline;
            while (!done() && PendingTimerCount == 0)
            {
                if (DateTimeOffset.UtcNow >= deadline)
                {
                    throw new TimeoutException("Nothing waits on a timer, so there is no time to advance.");
                }

                await Task.Delay(1, TestContext.Current.CancellationToken);
            }

            if (done())
            {
                return;
            }

            Advance(step);
        }
    }

    private sealed class ScheduledTimer(TimerCallback callback, object? state, TimeSpan period) : ITimer
    {
        public DateTimeOffset DueAt { get; set; }

        public bool Disposed { get; set; }

        public bool Fired { get; set; }

        public TimeSpan Period { get; } = period;

        public bool IsRecurring => Period > TimeSpan.Zero && Period != Timeout.InfiniteTimeSpan;

        public void InvokeCallback() => callback(state);

        public bool Change(TimeSpan dueTime, TimeSpan period) => true;

        public void Dispose() => Disposed = true;

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }
}
