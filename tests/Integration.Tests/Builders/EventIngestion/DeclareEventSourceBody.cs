namespace SmartSentinelEye.Integration.Tests.Builders.EventIngestion;

/// <summary>The wire shape of <c>POST /event-sources</c>, member names as on the wire.</summary>
internal sealed record DeclareEventSourceBody(string Source, string Mode);
