using System.Text.Json;

namespace SmartSentinelEye.Integration.Tests.Builders.EventIngestion;

internal sealed class IngestWebhookEventBodyBuilder
{
    private static readonly JsonElement DefaultPayload = Severity("high");

    private JsonElement payload = DefaultPayload;

    public IngestWebhookEventBodyBuilder WithPayload(JsonElement payload) { this.payload = payload; return this; }

    public IngestWebhookEventBodyBuilder WithSeverity(string severity) { payload = Severity(severity); return this; }

    public IngestWebhookEventBody Build() => new(null, null, payload);

    private static JsonElement Severity(string severity) =>
        JsonSerializer.SerializeToElement(new { severity }, JsonSerializerOptions.Web);
}
