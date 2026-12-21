using System.Text.Json.Serialization;

namespace SmartSentinelEye.Integration.Tests.Builders.StreamDistribution;

/// <summary>The wire shape of <c>POST /streams/authorize</c> for a path; the token is always written, a null action is left out.</summary>
internal sealed record AuthorizeStreamBody(
    string? Token,
    string Path,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Action);
