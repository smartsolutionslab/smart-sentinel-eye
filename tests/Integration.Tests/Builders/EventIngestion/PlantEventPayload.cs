namespace SmartSentinelEye.Integration.Tests.Builders.EventIngestion;

/// <summary>
/// The MQTT event payload, members named as on the wire because it is serialised with the default options.
/// <paramref name="occurredAt"/> and <paramref name="payload"/> are typed <see cref="object"/> so the value written decides the
/// form: a pre-formatted string stays a string, and a <see cref="DateTimeOffset"/> is written by the converter.
/// </summary>
internal sealed record PlantEventPayload(Guid eventId, string kind, object occurredAt, object payload);
