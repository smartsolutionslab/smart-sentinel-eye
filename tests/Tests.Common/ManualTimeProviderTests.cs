using System.Globalization;
using SmartSentinelEye.Tests.Common.Fakes;

namespace SmartSentinelEye.Tests.Common;

public class ManualTimeProviderTests
{
    private static readonly DateTimeOffset Start =
        DateTimeOffset.Parse("2026-05-28T08:14:33Z", CultureInfo.InvariantCulture);

    private readonly ManualTimeProvider time = new(Start);
    private readonly List<string> fired = [];

    [Fact]
    public void The_time_moves_only_when_it_is_advanced()
    {
        time.GetUtcNow().ShouldBe(Start);

        time.Advance(TimeSpan.FromSeconds(5));

        time.GetUtcNow().ShouldBe(Start.AddSeconds(5));
    }

    [Fact]
    public void A_one_shot_timer_fires_once_and_not_before_it_is_due()
    {
        using var timer = Register("once", TimeSpan.FromSeconds(10), Timeout.InfiniteTimeSpan);

        time.Advance(TimeSpan.FromSeconds(10) - TimeSpan.FromTicks(1));
        fired.ShouldBeEmpty();

        time.Advance(TimeSpan.FromTicks(1));
        time.Advance(TimeSpan.FromMinutes(1));

        fired.ShouldBe(["once"]);
        time.PendingTimerCount.ShouldBe(0);
    }

    [Fact]
    public void A_recurring_timer_fires_once_for_every_period_that_passed()
    {
        using var timer = Register("tick", TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10));

        time.Advance(TimeSpan.FromSeconds(35));

        fired.ShouldBe(["tick", "tick", "tick"]);
        time.PendingTimerCount.ShouldBe(1);
    }

    [Fact]
    public void Timers_due_together_fire_in_the_order_they_are_due()
    {
        using var late = Register("late", TimeSpan.FromSeconds(20), Timeout.InfiniteTimeSpan);
        using var early = Register("early", TimeSpan.FromSeconds(10), Timeout.InfiniteTimeSpan);

        time.Advance(TimeSpan.FromSeconds(30));

        fired.ShouldBe(["early", "late"]);
    }

    [Fact]
    public void A_disposed_timer_does_not_fire()
    {
        Register("gone", TimeSpan.FromSeconds(10), Timeout.InfiniteTimeSpan).Dispose();

        time.Advance(TimeSpan.FromMinutes(1));

        fired.ShouldBeEmpty();
    }

    [Fact]
    public async Task Waiting_for_a_timer_ends_when_it_is_registered()
    {
        var waiting = time.WaitForPendingTimersAsync(1, TimeSpan.FromSeconds(30));
        waiting.IsCompleted.ShouldBeFalse();

        using var timer = Register("once", TimeSpan.FromSeconds(10), Timeout.InfiniteTimeSpan);

        (await waiting).ShouldBeTrue();
    }

    [Fact]
    public async Task Waiting_for_a_timer_nobody_registers_reports_false()
    {
        (await time.WaitForPendingTimersAsync(1, TimeSpan.FromMilliseconds(20))).ShouldBeFalse();
    }

    [Fact]
    public void Elapsed_time_is_the_time_that_was_advanced()
    {
        var started = time.GetTimestamp();

        time.Advance(TimeSpan.FromMilliseconds(1500));

        time.GetElapsedTime(started).ShouldBe(TimeSpan.FromMilliseconds(1500));
    }

    [Fact]
    public async Task Advancing_in_steps_lets_a_loop_take_every_one_of_its_waits()
    {
        using CancellationTokenSource stop = new();
        List<DateTimeOffset> woke = [];
        var loop = WakeEverySecondAsync(woke, stop.Token);

        await time.AdvanceInStepsAsync(TimeSpan.FromSeconds(3), TimeSpan.FromMilliseconds(500), () => false);
        (await time.WaitForPendingTimersAsync(1, TimeSpan.FromSeconds(10))).ShouldBeTrue();
        await stop.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(() => loop);

        woke.ShouldBe([Start.AddSeconds(1), Start.AddSeconds(2), Start.AddSeconds(3)]);
    }

    [Fact]
    public async Task Advancing_in_steps_ends_as_soon_as_it_is_done()
    {
        using var timer = Register("tick", TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));

        await time.AdvanceInStepsAsync(TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(1), () => fired.Count == 2);

        time.GetUtcNow().ShouldBe(Start.AddSeconds(2));
    }

    private async Task WakeEverySecondAsync(List<DateTimeOffset> woke, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromSeconds(1), time, cancellationToken);
            woke.Add(time.GetUtcNow());
        }
    }

    private ITimer Register(string name, TimeSpan dueTime, TimeSpan period) =>
        time.CreateTimer(_ => fired.Add(name), null, dueTime, period);
}
