using System.Text.Json.Serialization;

namespace SmartSentinelEye.Integration.Tests.Builders.StreamDistribution;

/// <summary>The wire shape of <c>POST /streams/authorize</c>; the token is always written, the others are left out when null.</summary>
internal sealed record AuthorizeStreamBody(
    string? Token,
    string Path,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Action,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Password);
