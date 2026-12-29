using Azure.Storage.Blobs;
using SmartSentinelEye.EventIngestion.Application.Retention;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Retention;

public sealed class BlobEventDayArchive(BlobServiceClient blobs) : IEventDayArchive
{
    public const string ContainerName = "event-archive";

    public Task<Option<long>> RecordedCountAsync(EventDay day, CancellationToken cancellationToken) =>
        Task.FromResult(Option<long>.None);

    public Task<long> WriteAsync(
        EventDay day,
        IAsyncEnumerable<ArchivedEvent> events,
        CancellationToken cancellationToken) =>
        Task.FromResult((long)blobs.AccountName.Length);
}
