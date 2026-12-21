namespace SmartSentinelEye.Integration.Tests.Builders.StreamDistribution;

/// <summary>The wire shape of <c>POST /streams/authorize</c> for the control API; the password is always written.</summary>
internal sealed record AuthorizeApiBody(string Path, string Action, string? Password);
