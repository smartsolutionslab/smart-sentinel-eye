using System.Globalization;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Blobs.Specialized;
using OpenTelemetry;
using SmartSentinelEye.EventIngestion.Application.Retention;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Retention;

/// <summary>
/// One gzipped NDJSON blob per fab and day (ADR-0210). The number of events is written last, as
/// metadata: closing a blob's write stream commits whatever arrived, also after an error, so
/// content alone never proves a complete day.
/// </summary>
public sealed class BlobEventDayArchive(BlobServiceClient blobs) : IEventDayArchive
{
    public const string ContainerName = "event-archive";

    private const string EventCountKey = "events";
    private const string WriteKey = "write";

    public async Task<Option<long>> RecordedCountAsync(EventDay day, CancellationToken cancellationToken)
    {
        Ensure.That(day).IsNotNull();

        // A missing blob is an answer here, not a failed request to show in the traces.
        using var suppressed = SuppressInstrumentationScope.Begin();
        try
        {
            var properties = await BlobFor(day).GetPropertiesAsync(cancellationToken: cancellationToken);
            return RecordedIn(properties.Value.Metadata);
        }
        catch (RequestFailedException exception) when (exception.Status == 404)
        {
            return Option<long>.None;
        }
        catch (Exception exception) when (IsUnreachable(exception, cancellationToken))
        {
            throw new EventArchiveUnreachableException(exception);
        }
    }

    public async Task<long> WriteAsync(
        EventDay day,
        IAsyncEnumerable<ArchivedEvent> events,
        CancellationToken cancellationToken)
    {
        Ensure.That(day).IsNotNull();
        Ensure.That(events).IsNotNull();

        await using var enumerator = events.GetAsyncEnumerator(cancellationToken);
        if (!await enumerator.MoveNextAsync())
        {
            return 0;
        }

        try
        {
            return await WriteBlobAsync(BlobFor(day), enumerator, cancellationToken);
        }
        catch (Exception exception) when (IsUnreachable(exception, cancellationToken))
        {
            throw new EventArchiveUnreachableException(exception);
        }
    }

    public EventArchiveLocation LocationOf(EventMonth month)
    {
        Ensure.That(month).IsNotNull();

        return new EventArchiveLocation(ContainerName, MonthPath(month.Fab, month.FirstDay));
    }

    private async Task<long> WriteBlobAsync(
        BlockBlobClient blob,
        IAsyncEnumerator<ArchivedEvent> events,
        CancellationToken cancellationToken)
    {
        // Another process may have replaced the blob before its ETag is read. This tells whose content it is.
        var write = Guid.CreateVersion7().ToString("N");
        BlockBlobOpenWriteOptions options = new()
        {
            Metadata = new Dictionary<string, string> { [WriteKey] = write },
            HttpHeaders = new BlobHttpHeaders { ContentType = "application/x-ndjson" },
        };
        long written;
        await using (var content = await OpenAsync(blob, options, cancellationToken))
        {
            written = await ArchivedEventWriter.WriteAsync(events, content, cancellationToken);
        }

        var properties = await blob.GetPropertiesAsync(cancellationToken: cancellationToken);
        if (!properties.Value.Metadata.TryGetValue(WriteKey, out var found) || found != write)
        {
            throw new IOException($"Another process replaced {blob.Name} while it was written.");
        }

        await blob.SetMetadataAsync(
            new Dictionary<string, string> { [EventCountKey] = written.ToString(CultureInfo.InvariantCulture) },
            new BlobRequestConditions { IfMatch = properties.Value.ETag },
            cancellationToken);

        return written;
    }

    private async Task<Stream> OpenAsync(
        BlockBlobClient blob,
        BlockBlobOpenWriteOptions options,
        CancellationToken cancellationToken)
    {
        try
        {
            return await blob.OpenWriteAsync(overwrite: true, options, cancellationToken);
        }
        catch (RequestFailedException exception) when (exception.ErrorCode == BlobErrorCode.ContainerNotFound)
        {
            // Only now: access limited to the container may not even ask for its creation (ADR-0211).
            await blobs.GetBlobContainerClient(ContainerName).CreateIfNotExistsAsync(cancellationToken: cancellationToken);
            return await blob.OpenWriteAsync(overwrite: true, options, cancellationToken);
        }
    }

    private BlockBlobClient BlobFor(EventDay day) =>
        blobs.GetBlobContainerClient(ContainerName).GetBlockBlobClient(string.Create(
            CultureInfo.InvariantCulture,
            $"{MonthPath(day.Fab, day.Date)}/day={day.Date:dd}.ndjson.gz"));

    private static string MonthPath(FabIdentifier fab, DateOnly date) =>
        string.Create(CultureInfo.InvariantCulture, $"fab={fab.Value}/year={date:yyyy}/month={date:MM}");

    private static Option<long> RecordedIn(IDictionary<string, string> metadata) =>
        metadata.TryGetValue(EventCountKey, out var text)
        && long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var recorded)
            ? Option<long>.Some(recorded)
            : Option<long>.None;

    // Status 0 is the SDK's way of saying that no response arrived, a cancellation nobody asked for its
    // timeout. After retries it collects the attempts.
    private static bool IsUnreachable(Exception exception, CancellationToken cancellationToken) => exception switch
    {
        RequestFailedException failed => failed.Status == 0,
        OperationCanceledException => !cancellationToken.IsCancellationRequested,
        AggregateException attempts => attempts.InnerExceptions.Any(attempt => IsUnreachable(attempt, cancellationToken)),
        _ => false,
    };
}
