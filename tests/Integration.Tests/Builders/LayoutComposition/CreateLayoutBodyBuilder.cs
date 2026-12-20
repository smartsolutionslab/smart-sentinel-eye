namespace SmartSentinelEye.Integration.Tests.Builders.LayoutComposition;

internal sealed class CreateLayoutBodyBuilder
{
    private string name = "Line-fixed";
    private LayoutGridBody grid = new(1, 1);
    private IReadOnlyList<LayoutTileBody> tiles = [new LayoutTileBodyBuilder().Build()];

    public CreateLayoutBodyBuilder WithName(string name) { this.name = name; return this; }

    public CreateLayoutBodyBuilder WithGrid(int rows, int cols) { grid = new(rows, cols); return this; }

    public CreateLayoutBodyBuilder WithTiles(params LayoutTileBody[] tiles) { this.tiles = tiles; return this; }

    public CreateLayoutBody Build() => new(name, grid, tiles);
}
