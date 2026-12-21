namespace SmartSentinelEye.Integration.Tests.Builders.Identity;

/// <summary>The wire shape of <c>POST /devices/register</c>, member names as on the wire.</summary>
internal sealed record RegisterDeviceBody(string DeviceType, string DeviceIdentifier);
