namespace SmartSentinelEye.Integration.Tests.Builders.EventIngestion;

/// <summary>The wire shape of <c>POST /event-types</c>, member names as on the wire.</summary>
internal sealed record RegisterEventTypeBody(string Kind);
