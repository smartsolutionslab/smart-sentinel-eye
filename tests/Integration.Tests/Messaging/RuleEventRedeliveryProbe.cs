using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SmartSentinelEye.Integration.Tests.AuditObservability;
using SmartSentinelEye.Integration.Tests.Fixtures;
using SmartSentinelEye.Shared.Contracts.EventIngestion;

namespace SmartSentinelEye.Integration.Tests.Messaging;

/// <summary>
/// Delivers an ingested event to Automation's own queue. EventIngestion refuses a duplicate before it
/// announces anything, so a redelivery can only be produced behind it.
/// </summary>
internal static class RuleEventRedeliveryProbe
{
    private static readonly string MessageType = typeof(FabEventIngestedV1).FullName!;

    internal static async Task DeliverAsync(
        AspireFixture aspire,
        Guid envelope,
        FabEventIngestedV1 message,
        int times,
        CancellationToken cancellationToken)
    {
        using var broker = await AuditQueueProbe.ClientAsync(aspire, cancellationToken);

        var publish = new JsonObject
        {
            ["properties"] = new JsonObject
            {
                ["type"] = MessageType,
                ["message_id"] = envelope.ToString(),
                ["content_type"] = "application/json",
            },
            ["routing_key"] = $"automation.{MessageType}",
            ["payload"] = JsonSerializer.Serialize(message, JsonSerializerOptions.Web),
            ["payload_encoding"] = "string",
        };

        for (var delivery = 0; delivery < times; delivery++)
        {
            using StringContent body = new(publish.ToJsonString(), Encoding.UTF8, "application/json");
            var answer = await broker.PostAsync("/api/exchanges/%2F/amq.default/publish", body, cancellationToken);
            answer.EnsureSuccessStatusCode();
            (await answer.Content.ReadAsStringAsync(cancellationToken))
                .ShouldContain("true", customMessage: "the broker routed the event to no queue");
        }
    }

    internal static async Task<int> InboxRowsAsync(
        AspireFixture aspire,
        Guid envelope,
        CancellationToken cancellationToken)
    {
        await using var context = await aspire.CreateAutomationDbContextAsync(cancellationToken);
        return await context.Database
            .SqlQuery<int>(
                $"SELECT count(*)::int AS \"Value\" FROM wolverine_automation.wolverine_incoming_envelopes WHERE id = {envelope}")
            .SingleAsync(cancellationToken);
    }
}
