using System.Text.Json;
using System.Text.Json.Serialization;

namespace SmartSentinelEye.Integration.Tests.Builders.EventIngestion;

/// <summary>The wire shape of <c>POST /events/webhook/{name}</c>; the sites leave <c>kind</c> and <c>occurredAt</c> out.</summary>
internal sealed record IngestWebhookEventBody(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Kind,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? OccurredAt,
    JsonElement Payload);
