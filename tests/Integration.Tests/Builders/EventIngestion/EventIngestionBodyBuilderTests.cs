using System.Text.Json;
using SmartSentinelEye.Integration.Tests.Builders.WireEquivalence;

namespace SmartSentinelEye.Integration.Tests.Builders.EventIngestion;

[Trait("Category", "FixtureLogic")]
public sealed class EventIngestionBodyBuilderTests
{
    private static readonly DateTimeOffset OccurredAt = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

    [Fact]
    public void The_manual_event_builder_with_a_note_payload_writes_the_body_as_written_today()
    {
        var rowA = new { deviceId = "honesty-device", kind = "Direct-fixed", occurredAt = OccurredAt, payload = new { note = "spec 020 T016" } };

        var rowB = new IngestManualEventBodyBuilder()
            .WithDeviceId("honesty-device")
            .WithKind("Direct-fixed")
            .WithOccurredAt(OccurredAt)
            .WithNote("spec 020 T016")
            .Build();

        JsonSerializer.Serialize(rowB, JsonSerializerOptions.Web).ShouldBe(JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web));
        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read("EventIngestion/IngestManualEventBody.wire.json"));
    }

    [Fact]
    public void The_manual_event_builder_with_a_parsed_json_element_payload_writes_the_element_in_place()
    {
        var payload = JsonDocument.Parse("""{"note":"spec 336 manual-ingest revocation check"}""").RootElement;
        var rowA = new { deviceId = "manual-revocation-check", kind = "WebhookAlarm", occurredAt = OccurredAt, payload };

        var rowB = new IngestManualEventBodyBuilder()
            .WithDeviceId("manual-revocation-check")
            .WithKind("WebhookAlarm")
            .WithOccurredAt(OccurredAt)
            .WithPayload(payload)
            .Build();

        JsonSerializer.Serialize(rowB, JsonSerializerOptions.Web).ShouldBe(JsonSerializer.Serialize(rowA, JsonSerializerOptions.Web));
        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read("EventIngestion/IngestManualEventBody.wire.json"));
    }

    [Fact]
    public void The_manual_event_builder_defaults_serialise_device_kind_time_and_payload_in_that_order()
    {
        JsonSerializer.Serialize(new IngestManualEventBodyBuilder().Build(), JsonSerializerOptions.Web)
            .ShouldBe("""{"deviceId":"device-fixed","kind":"Kind-fixed","occurredAt":"2026-01-02T03:04:05+00:00","payload":{"note":"note-fixed"}}""");
    }

    [Fact]
    public void The_webhook_event_builder_default_carries_only_the_payload()
    {
        var rowA = new { payload = new { severity = "high" } };

        var rowB = new IngestWebhookEventBodyBuilder().Build();

        JsonSerializer.Serialize(rowB, JsonSerializerOptions.Web).ShouldBe("""{"payload":{"severity":"high"}}""");
        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read("EventIngestion/IngestWebhookEventBody.wire.json"));
    }

    [Fact]
    public void The_webhook_event_builder_with_a_parsed_json_element_payload_carries_only_the_payload()
    {
        var payload = JsonDocument.Parse("""{"severity":"high"}""").RootElement;
        var rowA = new { payload };

        var rowB = new IngestWebhookEventBodyBuilder().WithPayload(payload).Build();

        JsonSerializer.Serialize(rowB, JsonSerializerOptions.Web).ShouldBe("""{"payload":{"severity":"high"}}""");
        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read("EventIngestion/IngestWebhookEventBody.wire.json"));
    }

    [Fact]
    public void The_register_webhook_integration_builder_serialises_name_and_default_kind()
    {
        var rowA = new { name = "hook-fixed", defaultKind = "WebhookAlarm" };

        var rowB = new RegisterWebhookIntegrationBodyBuilder().Build();

        JsonSerializer.Serialize(rowB, JsonSerializerOptions.Web).ShouldBe("""{"name":"hook-fixed","defaultKind":"WebhookAlarm"}""");
        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read("EventIngestion/RegisterWebhookIntegrationBody.wire.json"));
    }

    [Fact]
    public void The_register_webhook_integration_builder_setter_replaces_the_name()
    {
        JsonSerializer.Serialize(new RegisterWebhookIntegrationBodyBuilder().WithName("other-hook").Build(), JsonSerializerOptions.Web)
            .ShouldBe("""{"name":"other-hook","defaultKind":"WebhookAlarm"}""");
    }

    [Fact]
    public void The_register_event_type_builder_serialises_the_kind_only()
    {
        var rowA = new { kind = "EventTypeFixed" };

        var rowB = new RegisterEventTypeBodyBuilder().Build();

        JsonSerializer.Serialize(rowB, JsonSerializerOptions.Web).ShouldBe("""{"kind":"EventTypeFixed"}""");
        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read("EventIngestion/RegisterEventTypeBody.wire.json"));
    }

    [Fact]
    public void The_register_event_type_builder_setter_replaces_the_kind()
    {
        JsonSerializer.Serialize(new RegisterEventTypeBodyBuilder().WithKind("Other").Build(), JsonSerializerOptions.Web)
            .ShouldBe("""{"kind":"Other"}""");
    }

    [Fact]
    public void The_declare_event_source_builder_serialises_source_then_mode()
    {
        var rowA = new { source = "source-fixed", mode = "Strict" };

        var rowB = new DeclareEventSourceBodyBuilder().Build();

        JsonSerializer.Serialize(rowB, JsonSerializerOptions.Web).ShouldBe("""{"source":"source-fixed","mode":"Strict"}""");
        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read("EventIngestion/DeclareEventSourceBody.wire.json"));
    }

    [Fact]
    public void The_declare_event_source_builder_setters_replace_source_and_mode()
    {
        JsonSerializer.Serialize(new DeclareEventSourceBodyBuilder().WithSource("s").WithMode("Discovery").Build(), JsonSerializerOptions.Web)
            .ShouldBe("""{"source":"s","mode":"Discovery"}""");
    }

    [Fact]
    public void The_change_event_source_mode_builder_serialises_the_mode_only()
    {
        var rowA = new { mode = "Discovery" };

        var rowB = new ChangeEventSourceModeBodyBuilder().Build();

        JsonSerializer.Serialize(rowB, JsonSerializerOptions.Web).ShouldBe("""{"mode":"Discovery"}""");
        WirePin.AssertEquivalent(rowA, rowB, WireRulesReader.Read("EventIngestion/ChangeEventSourceModeBody.wire.json"));
    }

    [Fact]
    public void The_change_event_source_mode_builder_setter_replaces_the_mode()
    {
        JsonSerializer.Serialize(new ChangeEventSourceModeBodyBuilder().WithMode("Strict").Build(), JsonSerializerOptions.Web)
            .ShouldBe("""{"mode":"Strict"}""");
    }
}
