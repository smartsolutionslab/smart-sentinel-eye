namespace SmartSentinelEye.Integration.Tests.Builders.LayoutComposition;

internal sealed class CreateWallBodyBuilder
{
    private string name = "Wall-fixed";
    private IReadOnlyList<Guid> scenes =
    [
        Guid.Parse("0190a000-0000-7000-8000-0000000000b1"),
        Guid.Parse("0190a000-0000-7000-8000-0000000000b2"),
    ];

    public CreateWallBodyBuilder WithName(string name) { this.name = name; return this; }

    public CreateWallBodyBuilder WithScenes(params Guid[] scenes) { this.scenes = scenes; return this; }

    public CreateWallBody Build() => new(name, scenes);
}
