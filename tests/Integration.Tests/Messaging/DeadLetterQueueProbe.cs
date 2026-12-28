using System.Text.Json;

namespace SmartSentinelEye.Integration.Tests.Messaging;

/// <summary>Reads the shared dead-letter queue through the management API and puts every message back.</summary>
internal static class DeadLetterQueueProbe
{
    internal const string QueueName = "wolverine-dead-letter-queue";

    internal static async Task<IReadOnlyList<DeadLetter>> ReadAsync(HttpClient broker, CancellationToken cancellationToken)
    {
        using var response = await broker.PostAsJsonAsync(
            $"/api/queues/%2F/{QueueName}/get",
            new { count = 100, ackmode = "ack_requeue_true", encoding = "auto" },
            cancellationToken);
        response.EnsureSuccessStatusCode();

        var messages = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);

        return
        [
            .. messages.EnumerateArray().Select(message => new DeadLetter(
                TypeOf(message.GetProperty("properties")),
                message.GetProperty("payload").GetString() ?? "")),
        ];
    }

    // The management API writes an empty property bag as an array.
    private static string TypeOf(JsonElement properties) =>
        properties.ValueKind == JsonValueKind.Object && properties.TryGetProperty("type", out var type)
            ? type.GetString() ?? "unknown"
            : "unknown";

    internal sealed record DeadLetter(string Type, string Payload);
}
