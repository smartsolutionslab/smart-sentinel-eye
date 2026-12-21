using System.Globalization;
using System.Text.Json;

namespace SmartSentinelEye.Integration.Tests.Builders.EventIngestion;

[Trait("Category", "FixtureLogic")]
public sealed class PlantEventPayloadPinTests
{
    private static readonly Guid EventIdentifier = Guid.Parse("01990000-0000-7000-8000-000000000001");

    private static readonly DateTimeOffset OccurredAt = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

    [Fact]
    public void The_mqtt_event_payload_with_a_note_as_written_today_serialises_event_kind_time_and_payload_in_that_order()
    {
        var kind = "StrictMode0123456789abcdef";

        // Row A: tests/Integration.Tests/EventIngestion/StrictSourceIngestIntegrationTests.cs:325 at the base (03ddbecb).
        // The same shape is written at DiscoverySourceHoldsIntegrationTests.cs:219, HeldEventTypePromotionIntegrationTests.cs:243,
        // DeadLetterReasonIntegrationTests.cs:191, PoisonDeliveryEscapeIntegrationTests.cs:200, OutageRecoveryIntegrationTests.cs:251,
        // RestartLosesNothingIntegrationTests.cs:311 and MqttResubscribeAfterBrokerOutageIntegrationTests.cs:407.
        var rowA = new
        {
            eventId = EventIdentifier,
            kind,
            occurredAt = OccurredAt.ToString("O", CultureInfo.InvariantCulture),
            payload = new { note = $"spec 269 strict-mode MQTT probe {kind}" },
        };

        var rowB = new PlantEventPayloadBuilder()
            .WithEventId(EventIdentifier)
            .WithKind(kind)
            .WithOccurredAt(OccurredAt.ToString("O", CultureInfo.InvariantCulture))
            .WithNote($"spec 269 strict-mode MQTT probe {kind}")
            .Build();

        JsonSerializer.Serialize(rowB).ShouldBe(JsonSerializer.Serialize(rowA));

        JsonSerializer.Serialize(rowA)
            .ShouldBe(
                """{"eventId":"01990000-0000-7000-""" +
                """8000-000000000001","kind":"StrictMode0123456789abcdef","occurredAt":"2026-01-02T03:04:05.0000000\u002B00:00","payload":""" +
                """{"note":"spec 269 strict-mode MQTT probe StrictMode0123456789abcdef"}}""");
    }

    [Fact]
    public void The_mqtt_event_payload_with_a_published_at_and_a_sequence_as_written_today_nests_both_in_the_payload_in_that_order()
    {
        var kind = "Throughput";
        var sequence = 7;

        // Row A: tests/Integration.Tests/EventIngestion/IngestThroughputMeasurementTests.cs:322 at the base (03ddbecb).
        // No other site writes this shape. It is built inside the stopwatch window at :260.
        var rowA = new
        {
            eventId = EventIdentifier,
            kind,
            occurredAt = OccurredAt.ToString("O", CultureInfo.InvariantCulture),
            payload = new
            {
                publishedAt = OccurredAt.ToString("O", CultureInfo.InvariantCulture),
                sequence,
            },
        };

        var rowB = new PlantEventPayloadBuilder()
            .WithEventId(EventIdentifier)
            .WithKind(kind)
            .WithOccurredAt(OccurredAt.ToString("O", CultureInfo.InvariantCulture))
            .WithThroughput(OccurredAt.ToString("O", CultureInfo.InvariantCulture), sequence)
            .Build();

        JsonSerializer.Serialize(rowB).ShouldBe(JsonSerializer.Serialize(rowA));

        JsonSerializer.Serialize(rowA)
            .ShouldBe(
                """{"eventId":"01990000-0000-7000-""" +
                """8000-000000000001","kind":"Throughput","occurredAt":"2026-01-02T03:04:05.0000000\u002B00:00","payload":""" +
                """{"publishedAt":"2026-01-02T03:04:05.0000000\u002B00:00","sequence":7}}""");
    }

    [Fact]
    public void The_mqtt_event_payload_with_a_cycle_time_as_written_today_carries_the_cycle_time_as_a_number_in_the_payload()
    {
        var kind = "PlcCycleStart";
        var cycleTime = 10;

        // Row A: tests/Integration.Tests/Fixtures/PlantFloor.cs:40 at the base (03ddbecb).
        // Its callers are PlantFloor.PublishAsync and AcceptToDecideLatencyTests.cs:401.
        var rowA = new
        {
            eventId = EventIdentifier,
            kind,
            occurredAt = OccurredAt.ToString("O", CultureInfo.InvariantCulture),
            payload = new { cycleTime },
        };

        var rowB = new PlantEventPayloadBuilder()
            .WithEventId(EventIdentifier)
            .WithKind(kind)
            .WithOccurredAt(OccurredAt.ToString("O", CultureInfo.InvariantCulture))
            .WithCycleTime(cycleTime)
            .Build();

        JsonSerializer.Serialize(rowB).ShouldBe(JsonSerializer.Serialize(rowA));

        JsonSerializer.Serialize(rowA)
            .ShouldBe(
                """{"eventId":"01990000-0000-7000-""" +
                """8000-000000000001","kind":"PlcCycleStart","occurredAt":"2026-01-02T03:04:05.0000000\u002B00:00","payload":""" +
                """{"cycleTime":10}}""");
    }

    [Fact]
    public void The_mqtt_event_payload_with_an_unformatted_time_as_written_today_serialises_the_time_in_the_default_json_form()
    {
        var identifier = EventIdentifier;

        // Row A: tests/Integration.Tests/Automation/FirstEventSplitTests.cs:125 at the base (03ddbecb).
        // A DateTimeOffset, not a string: written by the converter, with no seven-digit fraction and an unescaped plus.
        var rowA = new
        {
            eventId = identifier,
            kind = "PlcCycleStart",
            occurredAt = OccurredAt,
            payload = new { cycleTime = 10 },
        };

        var rowB = new PlantEventPayloadBuilder()
            .WithEventId(identifier)
            .WithKind("PlcCycleStart")
            .WithOccurredAt(OccurredAt)
            .WithCycleTime(10)
            .Build();

        JsonSerializer.Serialize(rowB).ShouldBe(JsonSerializer.Serialize(rowA));

        JsonSerializer.Serialize(rowA)
            .ShouldBe(
                """{"eventId":"01990000-0000-7000-""" +
                """8000-000000000001","kind":"PlcCycleStart","occurredAt":"2026-01-02T03:04:05+00:00","payload":""" +
                """{"cycleTime":10}}""");
    }
}

