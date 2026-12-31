using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.Shared.Contracts;
using SmartSentinelEye.Shared.Contracts.EventIngestion;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.EventIngestion.Application.Retention;

/// <summary>
/// Archives each day of events once it is past its retention, and removes a month once every one
/// of its days is, and is proven to be in the archive (ADR-0210).
/// </summary>
public sealed class EventRetentionHostedService(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    IOptions<EventRetentionOptions> options,
    IJourneyOrigin journeys,
    ILogger<EventRetentionHostedService> logger)
    : BackgroundService
{
    private const string OriginName = "remove archived events";

    private static readonly TimeSpan UnfinishedRunDelay = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // StartAsync must not wait for the database.
        await Task.Yield();

        if (!HasUsableArchive())
        {
            return;
        }

        var interval = options.Value.Interval;
        var soon = interval < UnfinishedRunDelay ? interval : UnfinishedRunDelay;
        try
        {
            while (true)
            {
                var finished = await RunOnceSafelyAsync(stoppingToken);
                await Task.Delay(finished ? interval : soon, timeProvider, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // expected on shutdown
        }
    }

    /// <summary>One run over every fab and month. False when something was left for a run soon after.</summary>
    public async Task<bool> RunOnceAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var retentionLock = scope.ServiceProvider.GetRequiredService<IEventRetentionLock>();
        var taken = await retentionLock.TryTakeAsync(cancellationToken);
        if (!taken.HasValue)
        {
            logger.EventRetentionRunsElsewhere();
            return false;
        }

        await using var held = taken.Value;
        return await ProcessMonthsAsync(cancellationToken);
    }

    private async Task<bool> ProcessMonthsAsync(CancellationToken cancellationToken)
    {
        // Ingest accepts events dated a little ahead; one of those must be too old as well once its month is gone.
        var expiry = timeProvider.GetUtcNow() - options.Value.Period - Event.MaximumFutureSkew;

        var finished = true;
        foreach (var month in await ListMonthsAsync(cancellationToken))
        {
            try
            {
                finished &= await ProcessAsync(month, expiry, cancellationToken);
            }
            catch (EventArchiveUnreachableException exception) when (!cancellationToken.IsCancellationRequested)
            {
                logger.EventArchiveUnreachable(exception, month.Fab, month.FirstDay);
                return false;
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                logger.EventMonthFailed(exception, month.Fab, month.FirstDay);
                finished = false;
            }
        }

        return finished;
    }

    private bool HasUsableArchive()
    {
        using var scope = scopeFactory.CreateScope();
        try
        {
            if (scope.ServiceProvider.GetService<IEventDayArchive>() is not null)
            {
                return true;
            }

            logger.EventRetentionWithoutArchive();
        }
        catch (Exception exception)
        {
            // Said now, not when the first day is due, which is months after the setting was made.
            logger.EventArchiveSetWrongly(exception);
        }

        return false;
    }

    // An escaping exception would stop the host.
    private async Task<bool> RunOnceSafelyAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await RunOnceAsync(cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.EventRetentionRunFailed(exception);
            return false;
        }
    }

    private async Task<IReadOnlyList<EventMonth>> ListMonthsAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IEventMonthInventory>().ListAsync(cancellationToken);
    }

    private async Task<bool> ProcessAsync(EventMonth month, DateTimeOffset expiry, CancellationToken cancellationToken)
    {
        List<EventDay> expiredDays = [.. month.ListDays().Where(day => day.End <= expiry)];
        if (expiredDays.Count == 0)
        {
            return true;
        }

        using var scope = scopeFactory.CreateScope();
        var archive = scope.ServiceProvider.GetRequiredService<IEventDayArchive>();
        var source = scope.ServiceProvider.GetRequiredService<IEventDaySource>();

        foreach (var day in expiredDays)
        {
            if (!(await archive.RecordedCountAsync(day, cancellationToken)).HasValue)
            {
                await ArchiveAsync(day, archive, source, cancellationToken);
            }
        }

        if (month.End > expiry)
        {
            return true;
        }

        var check = await CheckAsync(month, archive, source, cancellationToken);
        if (check.Verdict != ArchiveVerdict.Complete)
        {
            return check.Verdict == ArchiveVerdict.NeedsAPerson;
        }

        var inventory = scope.ServiceProvider.GetRequiredService<IEventMonthInventory>();
        return await RemoveAsync(
            month,
            AnnouncementFor(month, check.EventCount, archive.LocationOf(month)),
            inventory,
            cancellationToken);
    }

    private async Task ArchiveAsync(
        EventDay day,
        IEventDayArchive archive,
        IEventDaySource source,
        CancellationToken cancellationToken)
    {
        var count = await archive.WriteAsync(day, source.ReadAsync(day, cancellationToken), cancellationToken);
        if (count > 0)
        {
            logger.EventDayArchived(day.Fab, day.Date, count);
        }
    }

    private async Task<ArchiveCheck> CheckAsync(
        EventMonth month,
        IEventDayArchive archive,
        IEventDaySource source,
        CancellationToken cancellationToken)
    {
        var total = 0L;
        var verdict = ArchiveVerdict.Complete;
        foreach (var day in month.ListDays())
        {
            var stored = await source.CountAsync(day, cancellationToken);
            var recorded = (await archive.RecordedCountAsync(day, cancellationToken)).GetOrDefault(0);
            total += stored;

            if (recorded > stored)
            {
                // The archive may be the only copy of the rest, so it is not overwritten.
                logger.EventArchiveHoldsMore(day.Fab, day.Date, recorded, stored);
                verdict = ArchiveVerdict.NeedsAPerson;
            }
            else if (recorded < stored)
            {
                logger.EventArchiveIncomplete(day.Fab, day.Date, recorded, stored);
                await ArchiveAsync(day, archive, source, cancellationToken);
                verdict = verdict == ArchiveVerdict.NeedsAPerson ? verdict : ArchiveVerdict.WrittenAgain;
            }
        }

        return new ArchiveCheck(verdict, total);
    }

    private async Task<bool> RemoveAsync(
        EventMonth month,
        Option<EventMonthArchivedV1> announcement,
        IEventMonthInventory inventory,
        CancellationToken cancellationToken)
    {
        using var journey = journeys.Begin(OriginName);
        try
        {
            var removal = await inventory.RemoveAsync(month, announcement, cancellationToken);
            logger.EventMonthRemoval(month.Fab, month.FirstDay, announcement.Map(archived => archived.EventCount).GetOrDefault(0), removal);
            return removal != EventMonthRemoval.Blocked;
        }
        catch (Exception exception)
        {
            journey.Failed(exception);
            throw;
        }
    }

    private Option<EventMonthArchivedV1> AnnouncementFor(EventMonth month, long eventCount, EventArchiveLocation location)
    {
        if (eventCount == 0)
        {
            return Option<EventMonthArchivedV1>.None;
        }

        EventMetadata metadata = new(Guid.CreateVersion7(), timeProvider.GetUtcNow(), month.Fab.Value, null);
        return Option<EventMonthArchivedV1>.Some(new EventMonthArchivedV1(
            month.Fab.Value,
            month.Start,
            month.End,
            eventCount,
            location.Container,
            location.PathPrefix,
            metadata));
    }

    private enum ArchiveVerdict
    {
        Complete,
        WrittenAgain,
        NeedsAPerson,
    }

    private sealed record ArchiveCheck(ArchiveVerdict Verdict, long EventCount);
}
