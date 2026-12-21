namespace SmartSentinelEye.Integration.Tests.Builders.StreamDistribution;

internal sealed class AuthorizeApiBodyBuilder
{
    private string? password;

    public AuthorizeApiBodyBuilder WithPassword(string password) { this.password = password; return this; }

    public AuthorizeApiBodyBuilder WithoutPassword() { password = null; return this; }

    public AuthorizeApiBody Build() => new(string.Empty, "api", password);
}
