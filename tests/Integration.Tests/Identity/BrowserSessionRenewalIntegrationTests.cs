using System.Globalization;
using System.Text.Json;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.Identity;

/// <summary>
/// The browser clients renew while their refresh token is still alive (ADR-0198). The session windows are
/// provider defaults the realm file does not set, so only the running provider can say whether that holds.
/// </summary>
[Collection(AspireCollection.Name)]
public class BrowserSessionRenewalIntegrationTests(AspireFixture aspire)
{
    // oidc-client-ts's default for accessTokenExpiringNotificationTimeInSeconds, which both apps keep.
    private const int RenewalLeadSeconds = 60;

    // Room for a renewal that is retried, or late because the browser throttled its timer.
    private const int MarginSeconds = 300;

    private readonly RealmProbe realm = new(aspire);

    [Theory]
    [InlineData("management-web")]
    [InlineData("kiosk-web")]
    public async Task A_browser_client_renews_well_before_its_refresh_token_dies(string clientId)
    {
        using var admin = await realm.MasterRealmAdminClientAsync(CancellationToken.None);
        var realmSettings = await RealmProbe.ReadJsonAsync(
            admin, $"admin/realms/{RealmProbe.Realm}", CancellationToken.None);
        var clients = await RealmProbe.ReadJsonAsync(
            admin,
            $"admin/realms/{RealmProbe.Realm}/clients?clientId={Uri.EscapeDataString(clientId)}",
            CancellationToken.None);
        var attributes = clients.EnumerateArray().Single().GetProperty("attributes");

        var accessToken = ClientOverride(attributes, "access.token.lifespan")
            ?? RealmSeconds(realmSettings, "accessTokenLifespan");
        var refreshToken = RefreshTokenSeconds(realmSettings, attributes);

        (accessToken - RenewalLeadSeconds + MarginSeconds).ShouldBeLessThanOrEqualTo(
            refreshToken,
            $"'{clientId}' renews {accessToken - RenewalLeadSeconds} s after its token was issued, and the refresh "
            + $"token it renews with lives {refreshToken} s; without a clear margin every automatic renewal is refused");
    }

    /// <summary>The shortest window that applies; the provider reads 0 or an absent client value as "inherit".</summary>
    private static int RefreshTokenSeconds(JsonElement realmSettings, JsonElement attributes)
    {
        var idle = ClientOverride(attributes, "client.session.idle.timeout")
            ?? NonZero(RealmSeconds(realmSettings, "clientSessionIdleTimeout"));
        var max = ClientOverride(attributes, "client.session.max.lifespan")
            ?? NonZero(RealmSeconds(realmSettings, "clientSessionMaxLifespan"));

        int?[] windows =
        [
            RealmSeconds(realmSettings, "ssoSessionIdleTimeout"),
            RealmSeconds(realmSettings, "ssoSessionMaxLifespan"),
            idle,
            max,
        ];
        return windows.OfType<int>().Min();
    }

    private static int RealmSeconds(JsonElement realmSettings, string property)
    {
        realmSettings.TryGetProperty(property, out var value).ShouldBeTrue(
            $"the provider's realm representation did not include '{property}'");
        return value.GetInt32();
    }

    private static int? ClientOverride(JsonElement attributes, string name) =>
        attributes.TryGetProperty(name, out var value) && !string.IsNullOrEmpty(value.GetString())
            ? NonZero(int.Parse(value.GetString()!, CultureInfo.InvariantCulture))
            : null;

    private static int? NonZero(int seconds) => seconds > 0 ? seconds : null;
}
