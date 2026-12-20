namespace SmartSentinelEye.Integration.Tests.Builders.LayoutComposition;

internal sealed class EditWallScenesBodyBuilder
{
    private IReadOnlyList<Guid> scenes =
    [
        Guid.Parse("0190a000-0000-7000-8000-0000000000b1"),
        Guid.Parse("0190a000-0000-7000-8000-0000000000b2"),
    ];

    public EditWallScenesBodyBuilder WithScenes(params Guid[] scenes) { this.scenes = scenes; return this; }

    public EditWallScenesBody Build() => new(scenes);
}
