namespace SmartSentinelEye.Integration.Tests.Builders.StreamDistribution;

internal sealed class AuthorizeStreamBodyBuilder
{
    private string? token;
    private string path = "cam-0192f0e0-0000-7000-8000-000000000001";
    private string? action = "read";
    private string? password;

    public AuthorizeStreamBodyBuilder WithToken(string token) { this.token = token; return this; }

    public AuthorizeStreamBodyBuilder WithoutToken() { token = null; return this; }

    public AuthorizeStreamBodyBuilder WithPath(string path) { this.path = path; return this; }

    public AuthorizeStreamBodyBuilder WithAction(string action) { this.action = action; return this; }

    public AuthorizeStreamBodyBuilder WithoutAction() { action = null; return this; }

    public AuthorizeStreamBodyBuilder WithPassword(string password) { this.password = password; return this; }

    public AuthorizeStreamBodyBuilder WithoutPassword() { password = null; return this; }

    public AuthorizeStreamBody Build() => new(token, path, action, password);
}
