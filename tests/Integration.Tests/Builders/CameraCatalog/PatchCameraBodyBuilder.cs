namespace SmartSentinelEye.Integration.Tests.Builders.CameraCatalog;

internal sealed class PatchCameraBodyBuilder
{
    private string? name;
    private string? rtspUrl;

    public PatchCameraBodyBuilder WithName(string name) { this.name = name; return this; }

    public PatchCameraBodyBuilder WithRtspUrl(string rtspUrl) { this.rtspUrl = rtspUrl; return this; }

    public PatchCameraBody Build() => new(name, rtspUrl);
}
