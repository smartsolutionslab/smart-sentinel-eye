namespace SmartSentinelEye.Integration.Tests.Builders.Identity;

internal sealed class RegisterDeviceBodyBuilder
{
    private string deviceType = "plc";
    private string deviceIdentifier = "device-fixed";

    public RegisterDeviceBodyBuilder WithDeviceType(string deviceType) { this.deviceType = deviceType; return this; }

    public RegisterDeviceBodyBuilder WithDeviceIdentifier(string deviceIdentifier) { this.deviceIdentifier = deviceIdentifier; return this; }

    public RegisterDeviceBody Build() => new(deviceType, deviceIdentifier);
}
