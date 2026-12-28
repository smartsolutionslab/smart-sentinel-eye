namespace SmartSentinelEye.EventIngestion.Infrastructure.Tests.Fakes;

/// <summary>
/// A hand-written virtual clock; copied rather than shared because test projects do not reference each other.
/// </summary>
internal sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
{
    private readonly Lock gate = new();
    private readonly List<ScheduledTimer> timers = [];
    private DateTimeOffset now = start;

    // Completed and replaced on every CreateTimer call, so a waiter blocked on
    // its .Task wakes as soon as one more timer registers — event-driven, not
    // polled. See WaitForPendingTimersAsync.
    private TaskCompletionSource timerRegistered = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public override DateTimeOffset GetUtcNow()
    {
        lock (gate)
        {
            return now;
        }
    }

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
    /// Waits until at least <paramref name="count"/> timers are simultaneously
    /// pending, or <paramref name="timeout"/> (real wall-clock time — this
    /// provider's own virtual clock never advances on its own) elapses.
    ///
    /// <para>
    /// The deterministic alternative to sleeping a fixed real-time interval
    /// and hoping the hosted service's <c>StartAsync</c> has reached its
    /// bound's <see cref="CreateTimer"/> call by then.
    /// </para>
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
    /// Moves the clock forward by <paramref name="delta"/> and fires every
    /// timer now due, earliest first — repeatedly, so a jump of more than one
    /// <c>period</c> fires a recurring timer more than once, the same as a
    /// real clock running that long would. Firing runs the callback
    /// synchronously on the calling (test) thread. A one-shot timer
    /// (<c>period</c> is <see cref="Timeout.InfiniteTimeSpan"/>) is marked
    /// fired and never fires again; a recurring timer re-arms itself instead.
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
