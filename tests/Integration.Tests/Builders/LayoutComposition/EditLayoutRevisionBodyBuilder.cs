namespace SmartSentinelEye.Integration.Tests.Builders.LayoutComposition;

internal sealed class EditLayoutRevisionBodyBuilder
{
    private LayoutGridBody grid = new(1, 1);
    private IReadOnlyList<LayoutTileBody> tiles = [new LayoutTileBodyBuilder().Build()];

    public EditLayoutRevisionBodyBuilder WithGrid(int rows, int cols) { grid = new(rows, cols); return this; }

    public EditLayoutRevisionBodyBuilder WithTiles(params LayoutTileBody[] tiles) { this.tiles = tiles; return this; }

    public EditLayoutRevisionBody Build() => new(grid, tiles);
}
