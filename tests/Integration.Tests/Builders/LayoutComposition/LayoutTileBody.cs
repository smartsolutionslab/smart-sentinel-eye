using System.Text.Json.Serialization;

namespace SmartSentinelEye.Integration.Tests.Builders.LayoutComposition;

/// <summary>The wire shape of one tile; a plain tile leaves both spans out, a spanned tile writes both.</summary>
internal sealed record LayoutTileBody(
    Guid CameraIdentifier,
    Guid? OverlayIdentifier,
    int Row,
    int Col,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? RowSpan,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? ColSpan);
