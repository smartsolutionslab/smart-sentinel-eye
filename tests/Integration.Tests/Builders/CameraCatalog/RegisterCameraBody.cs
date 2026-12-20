namespace SmartSentinelEye.Integration.Tests.Builders.CameraCatalog;

/// <summary>The wire shape of <c>POST /cameras</c>, member names as on the wire.</summary>
internal sealed record RegisterCameraBody(string Name, string RtspUrl);
