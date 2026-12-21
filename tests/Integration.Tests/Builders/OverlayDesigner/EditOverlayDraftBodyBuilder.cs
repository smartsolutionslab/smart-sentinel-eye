namespace SmartSentinelEye.Integration.Tests.Builders.OverlayDesigner;

internal sealed class EditOverlayDraftBodyBuilder
{
    private IReadOnlyList<OverlayElementBody?>? elements = [new OverlayElementBodyBuilder().Build()];

    public EditOverlayDraftBodyBuilder WithElements(params OverlayElementBody[] elements) { this.elements = elements; return this; }

    public EditOverlayDraftBodyBuilder WithNullElement() { elements = [null]; return this; }

    public EditOverlayDraftBodyBuilder WithoutElements() { elements = null; return this; }

    public EditOverlayDraftBody Build() => new(elements);
}
