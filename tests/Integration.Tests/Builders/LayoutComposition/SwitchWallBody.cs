using System.Text.Json.Serialization;

namespace SmartSentinelEye.Integration.Tests.Builders.LayoutComposition;

/// <summary>The wire shape of <c>POST /walls/{wall}/switch</c>; the <c>next</c> target leaves <c>layout</c> out.</summary>
internal sealed record SwitchWallBody(
    string Target,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? Layout);
