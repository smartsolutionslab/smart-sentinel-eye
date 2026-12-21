namespace SmartSentinelEye.Integration.Tests.Builders.EventIngestion;

internal sealed class PlantEventPayloadBuilder
{
    private Guid eventId = Guid.Parse("01990000-0000-7000-8000-000000000001");
    private string kind = "Kind-fixed";
    private object occurredAt = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
    private object payload = new { note = "note-fixed" };

    public PlantEventPayloadBuilder WithEventId(Guid eventId) { this.eventId = eventId; return this; }

    public PlantEventPayloadBuilder WithKind(string kind) { this.kind = kind; return this; }

    public PlantEventPayloadBuilder WithOccurredAt(string occurredAt) { this.occurredAt = occurredAt; return this; }

    public PlantEventPayloadBuilder WithOccurredAt(DateTimeOffset occurredAt) { this.occurredAt = occurredAt; return this; }

    public PlantEventPayloadBuilder WithNote(string note) { payload = new { note }; return this; }

    public PlantEventPayloadBuilder WithThroughput(string publishedAt, int sequence)
    {
        payload = new { publishedAt, sequence };
        return this;
    }

    public PlantEventPayloadBuilder WithCycleTime(int cycleTime) { payload = new { cycleTime }; return this; }

    public PlantEventPayload Build() => new(eventId, kind, occurredAt, payload);
}
