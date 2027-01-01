using System.Globalization;
using Amazon.S3;
using Microsoft.Extensions.Logging;
using SmartSentinelEye.EventIngestion.Application.Retention;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.Shared.ArchiveStore;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Retention;

/// <summary>One archived object per fab and day (ADR-0213).</summary>
public sealed class S3EventDayArchive(IAmazonS3 store, ILogger<S3EventDayArchive> logger) : IEventDayArchive
{
    public const string BucketName = "event-archive";

    /// <summary>How long the store may send nothing in the middle of an answer.</summary>
    public TimeSpan ReadPatience { get; init; } = TimeSpan.FromMinutes(2);

    private ArchiveBucket Bucket => new(store, BucketName, logger) { ReadPatience = ReadPatience };

    public async Task<Option<long>> RecordedCountAsync(EventDay day, CancellationToken cancellationToken)
    {
        Ensure.That(day).IsNotNull();

        var record = await AskAsync(() => Bucket.FindAsync(PathOf(day), cancellationToken));
        return record.Map(found => found.Rows);
    }

    public async Task<long> WriteAsync(
        EventDay day,
        IAsyncEnumerable<ArchivedEvent> events,
        CancellationToken cancellationToken)
    {
        Ensure.That(day).IsNotNull();
        Ensure.That(events).IsNotNull();

        var replaces = await AskAsync(() => Bucket.FindVersionAsync(PathOf(day), cancellationToken));
        await using var enumerator = events.GetAsyncEnumerator(cancellationToken);
        if (!await enumerator.MoveNextAsync())
        {
            return 0;
        }

        var record = await AskAsync(() => Bucket.WriteAsync(
            PathOf(day),
            replaces,
            (content, token) => ArchivedEventWriter.WriteAsync(enumerator, content, token),
            cancellationToken));
        return record.Rows;
    }

    public EventArchiveLocation LocationOf(EventMonth month)
    {
        Ensure.That(month).IsNotNull();

        return new EventArchiveLocation(BucketName, MonthPath(month.Fab, month.FirstDay));
    }

    private static async Task<T> AskAsync<T>(Func<Task<T>> ask)
    {
        try
        {
            return await ask();
        }
        catch (ArchiveStoreUnreachableException exception)
        {
            throw new EventArchiveUnreachableException(exception);
        }
    }

    private static string PathOf(EventDay day) =>
        string.Create(CultureInfo.InvariantCulture, $"{MonthPath(day.Fab, day.Date)}/day={day.Date:dd}");

    private static string MonthPath(FabIdentifier fab, DateOnly date) =>
        string.Create(CultureInfo.InvariantCulture, $"fab={fab.Value}/year={date:yyyy}/month={date:MM}");
}
