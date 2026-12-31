using Amazon.S3;
using SmartSentinelEye.EventIngestion.Application.Retention;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Retention;

public sealed class S3EventDayArchive(IAmazonS3 store) : IEventDayArchive
{
    public const string BucketName = "event-archive";

    /// <summary>How long the store may send nothing while content is read back.</summary>
    public TimeSpan ReadPatience { get; init; } = TimeSpan.FromMinutes(2);

    public Task<Option<long>> RecordedCountAsync(EventDay day, CancellationToken cancellationToken) =>
        Task.FromResult(Option<long>.None);

    public Task<long> WriteAsync(
        EventDay day,
        IAsyncEnumerable<ArchivedEvent> events,
        CancellationToken cancellationToken) => Task.FromResult(0L);

    public EventArchiveLocation LocationOf(EventMonth month) =>
        new(store.Config?.ServiceURL ?? string.Empty, string.Empty);
}
