using SmartSentinelEye.EventIngestion.Infrastructure.Persistence;
using SmartSentinelEye.EventIngestion.Infrastructure.Tests.Fakes;
using Microsoft.Extensions.Logging;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Tests;

public class EventPartitionRolloverHostedServiceTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Runs_a_pass_at_start_and_another_every_24_hours()
    {
        var recorder = new PassRecorder();
        var timeProvider = new ManualTimeProvider(Start);
        var service = Build(recorder.RunAsync, timeProvider, new RecordingLogger());

        await service.StartAsync(CancellationToken.None);
        try
        {
            (await WaitUntilAsync(() => recorder.Instants.Count == 1)).ShouldBeTrue("no startup pass");
            (await timeProvider.WaitForPendingTimersAsync(1, TimeSpan.FromSeconds(2))).ShouldBeTrue();

            timeProvider.Advance(TimeSpan.FromHours(24));
            (await WaitUntilAsync(() => recorder.Instants.Count == 2)).ShouldBeTrue("no pass after 24 h");

            timeProvider.Advance(TimeSpan.FromHours(24));
            (await WaitUntilAsync(() => recorder.Instants.Count == 3)).ShouldBeTrue("no pass after 48 h");

            recorder.Instants.ShouldBe([Start, Start.AddHours(24), Start.AddHours(48)]);
        }
        finally
        {
            await service.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task Runs_no_second_pass_before_a_day_has_passed()
    {
        var recorder = new PassRecorder();
        var timeProvider = new ManualTimeProvider(Start);
        var service = Build(recorder.RunAsync, timeProvider, new RecordingLogger());

        await service.StartAsync(CancellationToken.None);
        try
        {
            (await WaitUntilAsync(() => recorder.Instants.Count == 1)).ShouldBeTrue("no startup pass");
            (await timeProvider.WaitForPendingTimersAsync(1, TimeSpan.FromSeconds(2))).ShouldBeTrue();

            timeProvider.Advance(TimeSpan.FromHours(23));
            await Task.Delay(200);

            recorder.Instants.Count.ShouldBe(1);
        }
        finally
        {
            await service.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task A_failed_pass_is_logged_at_error_and_the_next_day_still_runs()
    {
        var recorder = new PassRecorder { FailFirstPass = true };
        var timeProvider = new ManualTimeProvider(Start);
        var logger = new RecordingLogger();
        var service = Build(recorder.RunAsync, timeProvider, logger);

        await service.StartAsync(CancellationToken.None);
        try
        {
            (await WaitUntilAsync(() => logger.Entries.Any(e => e.Level == LogLevel.Error)))
                .ShouldBeTrue("the failed pass was not logged at Error");
            (await timeProvider.WaitForPendingTimersAsync(1, TimeSpan.FromSeconds(2))).ShouldBeTrue();

            timeProvider.Advance(TimeSpan.FromHours(24));

            (await WaitUntilAsync(() => recorder.Instants.Count == 2)).ShouldBeTrue("the next day did not run");
        }
        finally
        {
            await service.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task A_cancelled_pass_while_not_stopping_is_logged_and_the_next_day_still_runs()
    {
        var recorder = new PassRecorder { CancelFirstPass = true };
        var timeProvider = new ManualTimeProvider(Start);
        var logger = new RecordingLogger();
        var service = Build(recorder.RunAsync, timeProvider, logger);

        await service.StartAsync(CancellationToken.None);
        var logged = await WaitUntilAsync(() => logger.Entries.Any(e => e.Level >= LogLevel.Warning));
        var timerPending = await timeProvider.WaitForPendingTimersAsync(1, TimeSpan.FromSeconds(2));
        timeProvider.Advance(TimeSpan.FromHours(24));
        var ranNextDay = await WaitUntilAsync(() => recorder.Instants.Count == 2);
        await Record.ExceptionAsync(() => service.StopAsync(CancellationToken.None));

        logged.ShouldBeTrue("the cancelled pass was not logged");
        timerPending.ShouldBeTrue("the service stopped ticking after the cancelled pass");
        ranNextDay.ShouldBeTrue("the next day did not run after a cancelled pass");
    }

    [Fact]
    public async Task StartAsync_returns_while_the_first_pass_is_still_running()
    {
        var recorder = new PassRecorder { HangForever = true };
        var service = Build(recorder.RunAsync, new ManualTimeProvider(Start), new RecordingLogger());

        try
        {
            await service.StartAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(2));

            (await WaitUntilAsync(() => recorder.Instants.Count == 1)).ShouldBeTrue("the pass never started");
        }
        finally
        {
            await service.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task Stopping_during_a_pass_ends_quietly()
    {
        var recorder = new PassRecorder { HangForever = true };
        var logger = new RecordingLogger();
        var service = Build(recorder.RunAsync, new ManualTimeProvider(Start), logger);

        await service.StartAsync(CancellationToken.None);
        (await WaitUntilAsync(() => recorder.Instants.Count == 1)).ShouldBeTrue("the pass never started");

        await service.StopAsync(CancellationToken.None);

        logger.Entries.ShouldNotContain(e => e.Level >= LogLevel.Error);
    }

    private static EventPartitionRolloverHostedService Build(
        Func<DateTimeOffset, CancellationToken, Task> roll,
        TimeProvider timeProvider,
        ILogger logger) => new(roll, timeProvider, logger);

    private static async Task<bool> WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(2);
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (condition())
            {
                return true;
            }

            await Task.Delay(10);
        }

        return condition();
    }

    private sealed class PassRecorder
    {
        private readonly List<DateTimeOffset> instants = [];

        public bool FailFirstPass { get; init; }

        public bool HangForever { get; init; }

        public bool CancelFirstPass { get; init; }

        public IReadOnlyList<DateTimeOffset> Instants
        {
            get
            {
                lock (instants)
                {
                    return [.. instants];
                }
            }
        }

        public async Task RunAsync(DateTimeOffset now, CancellationToken cancellationToken)
        {
            int count;
            lock (instants)
            {
                instants.Add(now);
                count = instants.Count;
            }

            if (HangForever)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            if (CancelFirstPass && count == 1)
            {
                throw new OperationCanceledException("a timeout inside the pass, not a shutdown");
            }

            if (FailFirstPass && count == 1)
            {
                throw new InvalidOperationException("the first pass fails");
            }
        }
    }
}
