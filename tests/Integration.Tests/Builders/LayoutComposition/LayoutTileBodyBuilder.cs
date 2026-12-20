namespace SmartSentinelEye.Integration.Tests.Builders.LayoutComposition;

internal sealed class LayoutTileBodyBuilder
{
    private Guid camera = Guid.Parse("0190a000-0000-7000-8000-000000000001");
    private Guid? overlay;
    private int row;
    private int col;
    private int? rowSpan;
    private int? colSpan;

    public LayoutTileBodyBuilder WithCamera(Guid camera) { this.camera = camera; return this; }

    public LayoutTileBodyBuilder WithOverlay(Guid overlay) { this.overlay = overlay; return this; }

    public LayoutTileBodyBuilder At(int row, int col) { this.row = row; this.col = col; return this; }

    public LayoutTileBodyBuilder Spanning(int rowSpan, int colSpan) { this.rowSpan = rowSpan; this.colSpan = colSpan; return this; }

    public LayoutTileBody Build() => new(camera, overlay, row, col, rowSpan, colSpan);
}
