namespace SmartSentinelEye.Integration.Tests.Builders.Identity;

internal sealed class EnrollKioskBodyBuilder
{
    private string name = "t258-wall-fixed";

    public EnrollKioskBodyBuilder WithName(string name) { this.name = name; return this; }

    public EnrollKioskBody Build() => new(name);
}
