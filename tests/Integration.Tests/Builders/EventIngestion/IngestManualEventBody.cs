using System.Text.Json;

namespace SmartSentinelEye.Integration.Tests.Builders.EventIngestion;

/// <summary>The wire shape of <c>POST /events/manual</c>, member names as on the wire.</summary>
internal sealed record IngestManualEventBody(string DeviceId, string Kind, DateTimeOffset OccurredAt, JsonElement Payload);
