using System.Text.Json;

namespace SmartSentinelEye.Integration.Tests.Builders.EventIngestion;

internal sealed class IngestManualEventBodyBuilder
{
    private static readonly JsonElement DefaultPayload = Payload(new { note = "note-fixed" });

    private string deviceId = "device-fixed";
    private string kind = "Kind-fixed";
    private DateTimeOffset occurredAt = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
    private JsonElement payload = DefaultPayload;

    public IngestManualEventBodyBuilder WithDeviceId(string deviceId) { this.deviceId = deviceId; return this; }

    public IngestManualEventBodyBuilder WithKind(string kind) { this.kind = kind; return this; }

    public IngestManualEventBodyBuilder WithOccurredAt(DateTimeOffset occurredAt) { this.occurredAt = occurredAt; return this; }

    public IngestManualEventBodyBuilder WithPayload(JsonElement payload) { this.payload = payload; return this; }

    public IngestManualEventBodyBuilder WithNote(string note) { payload = Payload(new { note }); return this; }

    public IngestManualEventBodyBuilder WithSeededBy(string seededBy) { payload = Payload(new { seededBy }); return this; }

    public IngestManualEventBodyBuilder WithLine(int line) { payload = Payload(new { line }); return this; }

    public IngestManualEventBody Build() => new(deviceId, kind, occurredAt, payload);

    private static JsonElement Payload<T>(T value) => JsonSerializer.SerializeToElement(value, JsonSerializerOptions.Web);
}
