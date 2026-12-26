using System.Text.Json;

namespace SmartSentinelEye.Architecture.Tests;

/// <summary>
/// The browser clients' access-token lifetimes as declared (ADR-0198). What the running provider
/// makes of them is asked in <c>BrowserSessionRenewalIntegrationTests</c>.
/// </summary>
public class BrowserClientTokenLifespanTests
{
    private const string AccessTokenLifespan = "access.token.lifespan";

    [Theory]
    [InlineData("management-web")]
    [InlineData("kiosk-web")]
    public void A_session_bound_browser_client_declares_an_access_token_of_twenty_five_minutes(string clientId)
    {
        DeclaredLifespan(clientId).ShouldBe(
            "1500",
            $"'{clientId}' renews with a refresh token that dies after the 30-minute SSO idle window; "
            + "an access token that outlives the window makes every automatic renewal fail");
    }

    [Fact]
    public void Every_other_client_keeps_the_realm_wide_lifetime()
    {
        Realm().GetProperty("accessTokenLifespan").GetInt32().ShouldBe(3600);

        var overriding = Realm().GetProperty("clients").EnumerateArray()
            .Select(client => client.GetProperty("clientId").GetString()!)
            .Where(clientId => DeclaredLifespan(clientId) is not null);

        overriding.ShouldBe(["management-web", "kiosk-web"], ignoreOrder: true);
    }

    private static string? DeclaredLifespan(string clientId)
    {
        var client = Realm().GetProperty("clients").EnumerateArray()
            .Single(candidate => candidate.GetProperty("clientId").GetString() == clientId);

        return client.TryGetProperty("attributes", out var attributes)
            && attributes.TryGetProperty(AccessTokenLifespan, out var lifespan)
                ? lifespan.GetString()
                : null;
    }

    private static JsonElement Realm()
    {
        DirectoryInfo? candidate = new(AppContext.BaseDirectory);
        while (candidate is not null && !File.Exists(Path.Combine(candidate.FullName, "SmartSentinelEye.slnx")))
        {
            candidate = candidate.Parent;
        }

        var root = candidate
            ?? throw new InvalidOperationException($"could not locate the repository root above {AppContext.BaseDirectory}");

        var path = Path.Combine(root.FullName, "src", "AppHost", "Realms", "smart-sentinel-eye-realm.json");

        // The file carries a byte-order mark, which the JSON reader rejects.
        return JsonDocument.Parse(File.ReadAllText(path).TrimStart('\uFEFF')).RootElement;
    }
}
