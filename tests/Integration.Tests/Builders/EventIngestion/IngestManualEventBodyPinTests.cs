using System.Text.Json;

namespace SmartSentinelEye.Integration.Tests.Builders.EventIngestion;

[Trait("Category", "FixtureLogic")]
public sealed class IngestManualEventBodyPinTests
{
    private static readonly DateTimeOffset OccurredAt = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

    [Fact]
    public void The_manual_event_body_with_a_note_payload_as_written_today_serialises_device_kind_time_and_payload_in_that_order()
    {
        var kind = "Direct-fixed";

        // Row A: tests/Integration.Tests/EventIngestion/DirectWriteHonestyIntegrationTests.cs:32 at the base (1a49412d).
        // The same shape is written at DirectWriteHonestyIntegrationTests.cs:95, EventTypeRegistryIntegrationTests.cs:239,
        // FabPartitionProvisioningIntegrationTests.cs:85, IngestBackpressureIntegrationTests.cs:42,
        // OutboxSharesTheWritesFateTests.cs:83 and :142, the four IngestManualAsync copies and the three Body(kind) copies.
        var rowA = new
        {
            deviceId = "honesty-device",
            kind,
            occurredAt = OccurredAt,
            payload = new { note = "spec 020 T016" },
        };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe("""{"deviceId":"honesty-device","kind":"Direct-fixed","occurredAt":"2026-01-02T03:04:05+00:00","payload":{"note":"spec 020 T016"}}""");
    }

    [Fact]
    public void The_manual_event_body_with_a_seeded_by_payload_as_written_today_carries_that_payload_member_verbatim()
    {
        var kind = "Seed-fixed";
        var device = "seed-device";
        var occurredAt = OccurredAt;

        // Row A: tests/Integration.Tests/EventIngestion/ListEventsFilteringTests.cs:248 at the base (1a49412d).
        var rowA = new
        {
            deviceId = device,
            kind,
            occurredAt,
            payload = new { seededBy = nameof(IngestManualEventBodyPinTests) },
        };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe("""{"deviceId":"seed-device","kind":"Seed-fixed","occurredAt":"2026-01-02T03:04:05+00:00","payload":{"seededBy":"IngestManualEventBodyPinTests"}}""");
    }

    [Fact]
    public void The_manual_event_body_with_a_parsed_json_element_payload_as_written_today_writes_the_element_in_place()
    {
        var payload = JsonDocument.Parse("""{"note":"spec 336 manual-ingest revocation check"}""").RootElement;

        // Row A: tests/Integration.Tests/EventIngestion/ManualIngestRefusesRevokedWebhookCallerIntegrationTests.cs:127 at the base (1a49412d).
        var rowA = new
        {
            deviceId = "manual-revocation-check",
            kind = "WebhookAlarm",
            occurredAt = OccurredAt,
            payload,
        };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe("""{"deviceId":"manual-revocation-check","kind":"WebhookAlarm","occurredAt":"2026-01-02T03:04:05+00:00","payload":{"note":"spec 336 manual-ingest revocation check"}}""");
    }
}
