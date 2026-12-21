using System.Text.Json;

namespace SmartSentinelEye.Integration.Tests.Builders.EventIngestion;

internal sealed class IngestWebhookEventBodyBuilder
{
    private JsonElement payload = JsonSerializer.SerializeToElement(new { severity = "high" });

    public IngestWebhookEventBodyBuilder WithPayload(JsonElement payload) { this.payload = payload; return this; }

    public IngestWebhookEventBody Build() => new(null, null, payload);
}
