namespace SmartSentinelEye.Integration.Tests.Builders.OverlayDesigner;

internal sealed class CreateOverlayBodyBuilder
{
    private string name = "Ovl-fixed";
    private IReadOnlyList<OverlayElementBody?> elements = [new OverlayElementBodyBuilder().Build()];

    public CreateOverlayBodyBuilder WithName(string name) { this.name = name; return this; }

    public CreateOverlayBodyBuilder WithElements(params OverlayElementBody[] elements) { this.elements = elements; return this; }

    public CreateOverlayBodyBuilder WithNullElement() { elements = [null]; return this; }

    public CreateOverlayBody Build() => new(name, elements);
}
