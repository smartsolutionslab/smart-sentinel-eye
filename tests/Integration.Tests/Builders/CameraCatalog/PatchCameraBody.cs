using System.Text.Json.Serialization;

namespace SmartSentinelEye.Integration.Tests.Builders.CameraCatalog;

/// <summary>The wire shape of <c>PATCH /cameras/{camera}</c>; an unset member is left out, not sent as null.</summary>
internal sealed record PatchCameraBody(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Name,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RtspUrl);
