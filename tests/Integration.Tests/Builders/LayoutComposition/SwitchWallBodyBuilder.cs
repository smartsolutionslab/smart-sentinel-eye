namespace SmartSentinelEye.Integration.Tests.Builders.LayoutComposition;

internal sealed class SwitchWallBodyBuilder
{
    private string target = "next";
    private Guid? layout;

    public SwitchWallBodyBuilder ToLayout(Guid layout) { target = "layout"; this.layout = layout; return this; }

    public SwitchWallBody Build() => new(target, layout);
}
