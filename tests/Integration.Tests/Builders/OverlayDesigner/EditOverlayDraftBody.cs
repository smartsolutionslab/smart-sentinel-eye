using System.Text.Json.Serialization;

namespace SmartSentinelEye.Integration.Tests.Builders.OverlayDesigner;

/// <summary>The wire shape of <c>PATCH /overlays/{overlay}/revisions/{revision}</c>, member names as on the wire.</summary>
internal sealed record EditOverlayDraftBody(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<OverlayElementBody?>? Elements);
