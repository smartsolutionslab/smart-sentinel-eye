using System.Text.Json;
using SmartSentinelEye.Integration.Tests.Builders.WireEquivalence;

namespace SmartSentinelEye.Integration.Tests.Builders.EventIngestion;

[Trait("Category", "FixtureLogic")]
public sealed class IngestManualEventBodyPinTests
{
    private const string NoteRowA =
        """{"deviceId":"honesty-device","kind":"Direct-fixed","occurredAt":"2026-01-02T03:04:05+00:00","payload":{"note":"spec 020 T016"}}""";

    private const string SeededRowA =
        """{"deviceId":"seed-device","kind":"Seed-fixed","occurredAt":"2026-01-02T03:04:05+00:00","payload":{"seededBy":"IngestManualEventBodyPinTests"}}""";

    private const string ElementRowA =
        """{"deviceId":"manual-revocation-check","kind":"WebhookAlarm","occurredAt":"2026-01-02T03:04:05+00:00","payload":""" +
        """{"note":"spec 336 manual-ingest revocation check"}}""";

    private const string WireFile = "EventIngestion/IngestManualEventBody.wire.json";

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

    [Fact]
    public void The_manual_event_builder_with_a_note_payload_writes_the_row_a_bytes()
    {
        var rowB = new IngestManualEventBodyBuilder()
            .WithDeviceId("honesty-device")
            .WithKind("Direct-fixed")
            .WithOccurredAt(OccurredAt)
            .WithNote("spec 020 T016")
            .Build();

        JsonSerializer.Serialize(rowB, JsonSerializerOptions.Web).ShouldBe(NoteRowA);
        WirePin.AssertEquivalent(JsonDocument.Parse(NoteRowA).RootElement, rowB, WireRulesReader.Read(WireFile));
    }

    [Fact]
    public void The_manual_event_builder_with_a_seeded_by_payload_writes_the_row_a_bytes()
    {
        var rowB = new IngestManualEventBodyBuilder()
            .WithDeviceId("seed-device")
            .WithKind("Seed-fixed")
            .WithOccurredAt(OccurredAt)
            .WithSeededBy(nameof(IngestManualEventBodyPinTests))
            .Build();

        JsonSerializer.Serialize(rowB, JsonSerializerOptions.Web).ShouldBe(SeededRowA);
        WirePin.AssertEquivalent(JsonDocument.Parse(SeededRowA).RootElement, rowB, WireRulesReader.Read(WireFile));
    }

    [Fact]
    public void The_manual_event_builder_with_a_parsed_json_element_payload_writes_the_row_a_bytes()
    {
        var payload = JsonDocument.Parse("""{"note":"spec 336 manual-ingest revocation check"}""").RootElement;

        var rowB = new IngestManualEventBodyBuilder()
            .WithDeviceId("manual-revocation-check")
            .WithKind("WebhookAlarm")
            .WithOccurredAt(OccurredAt)
            .WithPayload(payload)
            .Build();

        JsonSerializer.Serialize(rowB, JsonSerializerOptions.Web).ShouldBe(ElementRowA);
        WirePin.AssertEquivalent(JsonDocument.Parse(ElementRowA).RootElement, rowB, WireRulesReader.Read(WireFile));
    }

    [Fact]
    public void The_manual_event_builder_with_a_line_payload_writes_the_line_member_as_the_rule_site_does()
    {
        var rowB = new IngestManualEventBodyBuilder()
            .WithDeviceId("spec296-device")
            .WithKind("LineStop")
            .WithOccurredAt(OccurredAt)
            .WithLine(3)
            .Build();

        JsonSerializer.Serialize(rowB, JsonSerializerOptions.Web)
            .ShouldBe("""{"deviceId":"spec296-device","kind":"LineStop","occurredAt":"2026-01-02T03:04:05+00:00","payload":{"line":3}}""");
    }

    [Fact]
    public void The_manual_event_builder_defaults_serialise_device_kind_time_and_payload_in_that_order()
    {
        JsonSerializer.Serialize(new IngestManualEventBodyBuilder().Build(), JsonSerializerOptions.Web)
            .ShouldBe("""{"deviceId":"device-fixed","kind":"Kind-fixed","occurredAt":"2026-01-02T03:04:05+00:00","payload":{"note":"note-fixed"}}""");
    }

    [Fact]
    public void The_manual_event_body_with_a_line_payload_as_written_today_carries_the_line_member_as_a_number()
    {
        var kind = "LineStop";

        // Row A: tests/Integration.Tests/Automation/RuleSwitchesAWallIntegrationTests.cs:580 at the base (92554bc9) (IngestManualAsync),
        // called with new { line = 3 } at :105, :139 and the other sites in that file. occurredAt is fixed here, UtcNow there.
        var rowA = new
        {
            deviceId = "spec296-device",
            kind,
            occurredAt = OccurredAt,
            payload = new { line = 3 },
        };

        JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web)
            .ShouldBe("""{"deviceId":"spec296-device","kind":"LineStop","occurredAt":"2026-01-02T03:04:05+00:00","payload":{"line":3}}""");
    }

    [Fact]
    public void The_manual_event_builder_with_a_line_payload_is_wire_equivalent_to_the_row_a_object()
    {
        var kind = "LineStop";
        var rowA = new
        {
            deviceId = "spec296-device",
            kind,
            occurredAt = OccurredAt,
            payload = new { line = 3 },
        };

        var rowB = new IngestManualEventBodyBuilder()
            .WithDeviceId("spec296-device")
            .WithKind(kind)
            .WithOccurredAt(OccurredAt)
            .WithLine(3)
            .Build();

        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read(WireFile));
    }
}
