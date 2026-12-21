namespace SmartSentinelEye.Integration.Tests.Builders.EventIngestion;

/// <summary>The wire shape of <c>PUT /event-sources/{source}/mode</c>, member names as on the wire.</summary>
internal sealed record ChangeEventSourceModeBody(string Mode);
