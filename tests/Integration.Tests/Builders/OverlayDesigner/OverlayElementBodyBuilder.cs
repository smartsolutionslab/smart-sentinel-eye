namespace SmartSentinelEye.Integration.Tests.Builders.OverlayDesigner;

internal sealed class OverlayElementBodyBuilder
{
    private string kind = "Text";
    private string? color = "#9F9F9FD9";
    private string? text = "Production Line 1";
    private decimal normalizedX = 0.5m;
    private decimal normalizedY = 0.05m;
    private decimal normalizedWidth = 0.3m;
    private decimal normalizedHeight = 0.08m;
    private int? fontSizePx = 48;

    public OverlayElementBodyBuilder WithKind(string kind) { this.kind = kind; return this; }

    public OverlayElementBodyBuilder WithColor(string color) { this.color = color; return this; }

    public OverlayElementBodyBuilder WithText(string text) { this.text = text; return this; }

    public OverlayElementBodyBuilder WithNullColor() { color = null; return this; }

    public OverlayElementBodyBuilder WithoutText() { text = null; return this; }

    public OverlayElementBodyBuilder At(decimal normalizedX, decimal normalizedY) { this.normalizedX = normalizedX; this.normalizedY = normalizedY; return this; }

    public OverlayElementBodyBuilder Sized(decimal normalizedWidth, decimal normalizedHeight) { this.normalizedWidth = normalizedWidth; this.normalizedHeight = normalizedHeight; return this; }

    public OverlayElementBodyBuilder WithFontSizePx(int fontSizePx) { this.fontSizePx = fontSizePx; return this; }

    public OverlayElementBodyBuilder WithoutFontSizePx() { fontSizePx = null; return this; }

    public OverlayElementBody Build() => new(kind, color, text, normalizedX, normalizedY, normalizedWidth, normalizedHeight, fontSizePx);
}
