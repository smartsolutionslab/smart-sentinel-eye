using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SmartSentinelEye.EventIngestion.Application.Retention;
using SmartSentinelEye.EventIngestion.Application.Tests.Fakes;
using SmartSentinelEye.EventIngestion.Domain.Event;

namespace SmartSentinelEye.EventIngestion.Application.Tests.Retention;

public sealed class EventRetentionHostedServiceTests
{
    // 90 days and 5 minutes after the end of May.
    private static readonly DateTimeOffset MayIsPast = new(2026, 8, 30, 0, 5, 0, TimeSpan.Zero);

    private static readonly EventMonth MunichMay = new(FabIdentifier.From("munich"), new DateOnly(2026, 5, 1));
    private static readonly EventMonth DresdenMay = new(FabIdentifier.From("dresden"), new DateOnly(2026, 5, 1));

    private readonly InMemoryEventMonths store = new();
    private readonly InMemoryEventDayArchive archive = new();
    private readonly SingleHolderLock retentionLock = new();
    private readonly CapturingLogger<EventRetentionHostedService> logger = new();
    private readonly RecordingJourneyOrigin journeys = new();

    [Fact]
    public async Task A_month_past_its_retention_is_archived_removed_and_announced()
    {
        store.Hold(MunichMay, (3, 2), (17, 5));

        (await RunAsync(MayIsPast)).ShouldBeTrue();

        archive[Day(MunichMay, 3)].ShouldBe(2);
        archive[Day(MunichMay, 17)].ShouldBe(5);
        store.Stored.ShouldBeEmpty();
        var announced = store.Announced.ShouldHaveSingleItem();
        announced.Fab.ShouldBe("munich");
        announced.MonthStart.ShouldBe(new DateTimeOffset(2026, 5, 1, 0, 0, 0, TimeSpan.Zero));
        announced.MonthEnd.ShouldBe(new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero));
        announced.EventCount.ShouldBe(7);
        announced.ArchiveContainer.ShouldBe("event-archive");
        announced.ArchivePathPrefix.ShouldBe("munich/2026-05");
        announced.Metadata.Fab.ShouldBe("munich");
        announced.Metadata.OccurredAt.ShouldBe(MayIsPast);
        journeys.Begun.Count.ShouldBe(1);
        journeys.Open.ShouldBe(0);
    }

    [Fact]
    public async Task A_month_stays_until_its_last_moment_is_90_days_and_5_minutes_old()
    {
        store.Hold(MunichMay, (30, 1), (31, 1));

        (await RunAsync(MayIsPast.AddSeconds(-1))).ShouldBeTrue();

        store.Stored.ShouldBe([MunichMay]);
        archive.Written.ShouldBe([Day(MunichMay, 30)]);
    }

    [Fact]
    public async Task Days_past_their_retention_are_archived_while_their_month_stays()
    {
        store.Hold(MunichMay, (1, 1), (2, 1), (3, 1));

        await RunAsync(Day(MunichMay, 2).End + TimeSpan.FromDays(90) + TimeSpan.FromMinutes(5));

        archive.Written.ShouldBe([Day(MunichMay, 1), Day(MunichMay, 2)]);
        store.Stored.ShouldBe([MunichMay]);
        store.Announced.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_longer_period_keeps_events_longer()
    {
        store.Hold(MunichMay, (1, 1));

        await RunAsync(MayIsPast, new EventRetentionOptions { Period = TimeSpan.FromDays(180) });

        store.Stored.ShouldBe([MunichMay]);
        archive.Written.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_complete_day_is_not_written_twice_after_the_process_stopped_before_the_removal()
    {
        store.Hold(MunichMay, (3, 2));
        archive[Day(MunichMay, 3)] = 2;

        (await RunAsync(MayIsPast)).ShouldBeTrue();

        archive.Written.ShouldBeEmpty();
        store.Stored.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_day_archived_with_too_few_events_keeps_the_month_and_is_written_again()
    {
        store.Hold(MunichMay, (3, 5), (4, 1));
        archive[Day(MunichMay, 3)] = 4;

        (await RunAsync(MayIsPast)).ShouldBeFalse();

        store.Stored.ShouldBe([MunichMay]);
        archive[Day(MunichMay, 3)].ShouldBe(5);

        (await RunAsync(MayIsPast)).ShouldBeTrue();
        store.Stored.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_write_that_lost_an_event_keeps_the_month()
    {
        store.Hold(MunichMay, (3, 5));
        archive.LostPerWrite = 1;

        (await RunAsync(MayIsPast)).ShouldBeFalse();
        (await RunAsync(MayIsPast)).ShouldBeFalse();

        store.Stored.ShouldBe([MunichMay]);
        store.Announced.ShouldBeEmpty();
    }

    [Fact]
    public async Task An_archive_holding_more_events_than_the_store_is_left_alone_and_the_month_stays()
    {
        store.Hold(MunichMay, (3, 5));
        archive[Day(MunichMay, 3)] = 6;

        (await RunAsync(MayIsPast)).ShouldBeTrue("only a person can settle this, so running again soon would not help");

        archive[Day(MunichMay, 3)].ShouldBe(6);
        archive.Written.ShouldBeEmpty();
        store.Stored.ShouldBe([MunichMay]);
        ErrorsNaming("munich", "2026-05-03").ShouldBe(1);
    }

    [Fact]
    public async Task A_month_without_events_goes_without_an_announcement()
    {
        store.Hold(MunichMay);

        (await RunAsync(MayIsPast)).ShouldBeTrue();

        store.Stored.ShouldBeEmpty();
        store.Announced.ShouldBeEmpty();
        archive.Written.ShouldBeEmpty();
    }

    [Fact]
    public async Task One_failing_fab_does_not_stop_the_others()
    {
        store.Hold(MunichMay, (3, 1));
        store.Hold(DresdenMay, (3, 1));
        archive.FailingFabs.Add(MunichMay.Fab);

        (await RunAsync(MayIsPast)).ShouldBeFalse();

        store.Stored.ShouldBe([MunichMay]);
        store.Announced.ShouldHaveSingleItem().Fab.ShouldBe("dresden");
        ErrorsNaming("munich", "2026-05").ShouldBe(1);
    }

    [Fact]
    public async Task An_unreachable_archive_ends_the_run_after_one_line_and_a_later_run_catches_up()
    {
        store.Hold(MunichMay, (3, 1));
        store.Hold(DresdenMay, (3, 1));
        archive.Unreachable = true;

        (await RunAsync(MayIsPast)).ShouldBeFalse();

        store.Stored.Count.ShouldBe(2);
        logger.Entries.Count(entry => entry.Level >= LogLevel.Warning).ShouldBe(1);
        ErrorsNaming("munich", "2026-05").ShouldBe(1);

        archive.Unreachable = false;
        (await RunAsync(MayIsPast)).ShouldBeTrue();
        store.Stored.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_blocked_month_is_left_for_a_run_soon_after()
    {
        store.Hold(MunichMay, (3, 1));
        store.Blocked.Add(MunichMay);

        (await RunAsync(MayIsPast)).ShouldBeFalse();
        store.Blocked.Clear();
        (await RunAsync(MayIsPast)).ShouldBeTrue();

        store.Announced.Count.ShouldBe(1);
    }

    [Fact]
    public async Task The_service_runs_at_startup_and_then_daily()
    {
        ElapsingTimeProvider time = new(MayIsPast);

        await RunServiceUntilAsync(time, () => time.Waits.Count >= 3);

        store.Listings.ShouldBeGreaterThanOrEqualTo(3);
        time.Waits.ShouldAllBe(wait => wait == TimeSpan.FromDays(1));
    }

    [Fact]
    public async Task The_service_runs_again_after_5_minutes_when_something_was_left_undone()
    {
        store.Hold(MunichMay, (3, 1));
        archive.Unreachable = true;
        ElapsingTimeProvider time = new(MayIsPast);

        await RunServiceUntilAsync(time, () => time.Waits.Count >= 2);

        time.Waits.ShouldAllBe(wait => wait == TimeSpan.FromMinutes(5));
    }

    [Fact]
    public async Task Without_an_archive_store_nothing_is_read_or_removed_and_one_line_says_so()
    {
        store.Hold(MunichMay, (3, 1));
        ElapsingTimeProvider time = new(MayIsPast);

        await RunServiceUntilAsync(time, () => logger.Entries.Count > 0, withArchive: false);

        store.Listings.ShouldBe(0);
        store.Stored.ShouldBe([MunichMay]);
        time.Waits.ShouldBeEmpty();
        logger.Entries.ShouldHaveSingleItem().Level.ShouldBe(LogLevel.Warning);
    }

    [Fact]
    public async Task While_another_process_archives_nothing_is_touched_and_a_run_follows_soon()
    {
        store.Hold(MunichMay, (3, 1));
        retentionLock.TakenElsewhere = true;

        (await RunAsync(MayIsPast)).ShouldBeFalse();

        store.Stored.ShouldBe([MunichMay]);
        archive.Written.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_lock_is_held_while_a_month_is_removed_and_free_after_the_run()
    {
        store.Hold(MunichMay, (3, 1));
        store.OnRemove = () => retentionLock.Held.ShouldBeTrue();

        (await RunAsync(MayIsPast)).ShouldBeTrue();

        retentionLock.Held.ShouldBeFalse();
    }

    [Fact]
    public async Task A_wrong_store_setting_is_logged_once_at_the_start_and_does_not_stop_the_service()
    {
        ElapsingTimeProvider time = new(MayIsPast);
        await using var provider = Services(
            services => services.AddScoped<IEventDayArchive>(_ => throw new InvalidOperationException("no SecretKey")));
        using var service = Service(provider, time, new EventRetentionOptions());

        await service.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => time.Waits.Count >= 2 || service.ExecuteTask!.IsCompleted);

        service.ExecuteTask!.IsFaulted.ShouldBeFalse(service.ExecuteTask.Exception?.Message);
        var logged = logger.Entries.ShouldHaveSingleItem();
        logged.Level.ShouldBe(LogLevel.Error);
        logged.Exception.ShouldNotBeNull().Message.ShouldBe("no SecretKey");
        time.Waits.ShouldBeEmpty();
        store.Listings.ShouldBe(0);
        await service.StopAsync(CancellationToken.None);
    }

    private static EventDay Day(EventMonth month, int day) => new(month.Fab, month.FirstDay.AddDays(day - 1));

    private int ErrorsNaming(string fab, string date) =>
        logger.Entries.Count(entry =>
            entry.Level == LogLevel.Error
            && entry.Message.Contains(fab, StringComparison.Ordinal)
            && entry.Message.Contains(date, StringComparison.Ordinal));

    private async Task<bool> RunAsync(DateTimeOffset now, EventRetentionOptions? options = null)
    {
        await using var provider = Services(services => services.AddSingleton<IEventDayArchive>(archive));
        using var service = Service(provider, new ElapsingTimeProvider(now), options ?? new EventRetentionOptions());
        return await service.RunOnceAsync(TestContext.Current.CancellationToken);
    }

    private async Task RunServiceUntilAsync(ElapsingTimeProvider time, Func<bool> reached, bool withArchive = true)
    {
        await using var provider = Services(services =>
        {
            if (withArchive)
            {
                services.AddSingleton<IEventDayArchive>(archive);
            }
        });
        using var service = Service(provider, time, new EventRetentionOptions());
        await service.StartAsync(CancellationToken.None);
        await WaitUntilAsync(reached);
        await service.StopAsync(CancellationToken.None);
    }

    private static async Task WaitUntilAsync(Func<bool> reached)
    {
        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(10);
        while (!reached() && DateTimeOffset.UtcNow < deadline)
        {
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }

        reached().ShouldBeTrue("the service did not get there within 10 seconds");
    }

    private ServiceProvider Services(Action<IServiceCollection> addArchive)
    {
        ServiceCollection services = new();
        services
            .AddSingleton<IEventMonthInventory>(store)
            .AddSingleton<IEventDaySource>(store)
            .AddSingleton<IEventRetentionLock>(retentionLock);
        addArchive(services);
        return services.BuildServiceProvider();
    }

    private EventRetentionHostedService Service(
        ServiceProvider provider,
        TimeProvider time,
        EventRetentionOptions options) =>
        new(provider.GetRequiredService<IServiceScopeFactory>(), time, Options.Create(options), journeys, logger);
}
