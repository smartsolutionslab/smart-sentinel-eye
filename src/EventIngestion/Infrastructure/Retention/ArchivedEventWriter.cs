using System.Buffers;
using System.IO.Compression;
using System.Text.Json;
using SmartSentinelEye.EventIngestion.Application.Retention;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Retention;

/// <summary>Writes events as gzipped NDJSON, one line each.</summary>
internal static class ArchivedEventWriter
{
    private const int FlushThresholdBytes = 64 * 1024;

    public static async Task<long> WriteAsync(
        IAsyncEnumerator<ArchivedEvent> events,
        Stream destination,
        CancellationToken cancellationToken)
    {
        ArrayBufferWriter<byte> buffer = new(2 * FlushThresholdBytes);
        await using GZipStream gzip = new(destination, CompressionLevel.Optimal, leaveOpen: true);
        await using Utf8JsonWriter json = new(buffer);

        var written = 0L;
        do
        {
            WriteLine(json, buffer, events.Current);
            written++;
            if (buffer.WrittenCount >= FlushThresholdBytes)
            {
                await gzip.WriteAsync(buffer.WrittenMemory, cancellationToken);
                buffer.ResetWrittenCount();
            }
        }
        while (await events.MoveNextAsync());

        await gzip.WriteAsync(buffer.WrittenMemory, cancellationToken);
        return written;
    }

    private static void WriteLine(Utf8JsonWriter json, ArrayBufferWriter<byte> buffer, ArchivedEvent archivedEvent)
    {
        var (identifier, fab, source, device, kind, occurredAt, ingestedAt, payload, version) = archivedEvent;

        json.WriteStartObject();
        json.WriteString(nameof(ArchivedEvent.EventIdentifier), identifier);
        json.WriteString(nameof(ArchivedEvent.Fab), fab);
        json.WriteString(nameof(ArchivedEvent.Source), source);
        json.WriteString(nameof(ArchivedEvent.Device), device);
        json.WriteString(nameof(ArchivedEvent.Kind), kind);
        json.WriteString(nameof(ArchivedEvent.OccurredAt), occurredAt);
        json.WriteString(nameof(ArchivedEvent.IngestedAt), ingestedAt);
        json.WritePropertyName(nameof(ArchivedEvent.Payload));

        // Postgres has checked it, and jsonb text has no line break outside a string, where it is escaped.
        json.WriteRawValue(payload, skipInputValidation: true);
        json.WriteNumber(nameof(ArchivedEvent.Version), version);
        json.WriteEndObject();
        json.Flush();
        json.Reset();

        buffer.Write("\n"u8);
    }
}
