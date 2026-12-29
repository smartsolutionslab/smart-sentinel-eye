using System.Runtime.CompilerServices;
using SmartSentinelEye.EventIngestion.Application.Retention;
using SmartSentinelEye.Shared.Contracts.EventIngestion;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.EventIngestion.Application.Tests.Fakes;

/// <summary>The event store by month and day. A day holds as many events as its number says.</summary>
public sealed class InMemoryEventMonths : IEventMonthInventory, IEventDaySource
{
    private readonly Dictionary<EventMonth, Dictionary<DateOnly, int>> months = [];

    public IReadOnlyCollection<EventMonth> Stored => months.Keys;

    public List<EventMonthArchivedV1> Announced { get; } = [];

    public HashSet<EventMonth> Blocked { get; } = [];

    public Action OnRemove { get; set; } = () => { };

    public int Listings { get; private set; }

    public void Hold(EventMonth month, params (int Day, int Events)[] days) =>
        months[month] = days.ToDictionary(day => month.FirstDay.AddDays(day.Day - 1), day => day.Events);

    public Task<IReadOnlyList<EventMonth>> ListAsync(CancellationToken cancellationToken)
    {
        Listings++;
        return Task.FromResult<IReadOnlyList<EventMonth>>([.. months.Keys]);
    }

    public Task<EventMonthRemoval> RemoveAsync(
        EventMonth month,
        Option<EventMonthArchivedV1> announcement,
        CancellationToken cancellationToken)
    {
        if (Blocked.Contains(month))
        {
            return Task.FromResult(EventMonthRemoval.Blocked);
        }

        OnRemove();
        months.Remove(month).ShouldBeTrue();
        if (announcement.HasValue)
        {
            Announced.Add(announcement.Value);
        }

        return Task.FromResult(EventMonthRemoval.Removed);
    }

    public Task<long> CountAsync(EventDay day, CancellationToken cancellationToken) =>
        Task.FromResult((long)EventsOn(day));

    public async IAsyncEnumerable<ArchivedEvent> ReadAsync(
        EventDay day,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await Task.Yield();
        for (var index = 0; index < EventsOn(day); index++)
        {
            yield return new ArchivedEvent(
                Guid.CreateVersion7(), day.Fab.Value, "plc", "station-4", "Alarm", day.Start, day.Start, "{}", 0);
        }
    }

    private int EventsOn(EventDay day) =>
        months[new EventMonth(day.Fab, new DateOnly(day.Date.Year, day.Date.Month, 1))].GetValueOrDefault(day.Date);
}
