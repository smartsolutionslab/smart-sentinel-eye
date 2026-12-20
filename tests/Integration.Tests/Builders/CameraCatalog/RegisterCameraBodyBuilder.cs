namespace SmartSentinelEye.Integration.Tests.Builders.CameraCatalog;

internal sealed class RegisterCameraBodyBuilder
{
    private string name = "Line-1-Entrance";
    private string rtspUrl = "rtsp://10.0.5.12/h264";

    public RegisterCameraBodyBuilder WithName(string name) { this.name = name; return this; }

    public RegisterCameraBodyBuilder WithRtspUrl(string rtspUrl) { this.rtspUrl = rtspUrl; return this; }

    public RegisterCameraBody Build() => new(name, rtspUrl);
}
