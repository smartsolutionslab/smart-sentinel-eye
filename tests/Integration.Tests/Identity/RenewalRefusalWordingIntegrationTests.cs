using System.Net.Http.Json;
using System.Text.Json;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.Identity;

/// <summary>
/// The kiosk tells a spent session from a revoked screen by the exact words of
/// the provider's answer (<c>classifyRenewalFailure</c> in
/// <c>apps/kiosk-web/src/app/identityFailure.ts</c>). Its own tests type those
/// words in; these ask the provider the stack runs. A failure here after a
/// Keycloak upgrade means the constant there has to follow.
/// </summary>
[Collection(AspireCollection.Name)]
public sealed class RenewalRefusalWordingIntegrationTests(AspireFixture aspire) : IAsyncLifetime
{
    private const string ProbePassword = "Renewal-Probe-Pw1";
    private const string ShortSessionSeconds = "3";

    private readonly RealmProbe realm = new(aspire);
    private readonly string clientId = $"renewal-wording-{Guid.CreateVersion7():N}";
    private string userId = string.Empty;

    private string Username => clientId;

    public async ValueTask InitializeAsync()
    {
        await realm.PlantPasswordGrantClientAsync(clientId, [], CancellationToken.None);
        userId = await realm.CreateUserAsync(Username, CancellationToken.None);

        using var admin = await realm.AuthorisedAdminClientAsync(CancellationToken.None);
        // A user without a full profile is refused its password grant as "not fully set up".
        await PutAsync(admin, $"users/{userId}", new
        {
            enabled = true,
            firstName = "Renewal",
            lastName = "Probe",
            email = $"{Username}@renewal-probe.test",
        });
        await PutAsync(admin, $"users/{userId}/reset-password", new { type = "password", value = ProbePassword, temporary = false });
    }

    public async ValueTask DisposeAsync()
    {
        await realm.DeleteAsync(clientId, CancellationToken.None);
        if (userId.Length > 0)
        {
            await realm.DeleteUserAsync(userId, CancellationToken.None);
        }
    }

    [Fact]
    public async Task A_session_that_ran_out_is_answered_Token_is_not_active()
    {
        await ShortenSessionsAsync();
        var (refreshToken, livesFor) = await SignInAsync();

        await Task.Delay(livesFor + TimeSpan.FromSeconds(1));

        (await RenewAsync(refreshToken)).ShouldBe(("invalid_grant", "Token is not active"));
    }

    [Fact]
    public async Task A_disabled_account_is_answered_User_disabled()
    {
        var (refreshToken, _) = await SignInAsync();

        using var admin = await realm.AuthorisedAdminClientAsync(CancellationToken.None);
        await PutAsync(admin, $"users/{userId}", new { enabled = false });

        (await RenewAsync(refreshToken)).ShouldBe(("invalid_grant", "User disabled"));
    }

    [Fact]
    public async Task A_session_an_administrator_signed_out_is_answered_Session_not_active()
    {
        var (refreshToken, _) = await SignInAsync();

        using var admin = await realm.AuthorisedAdminClientAsync(CancellationToken.None);
        using var signedOut = await admin.PostAsync(
            $"admin/realms/{RealmProbe.Realm}/users/{userId}/logout", content: null);
        signedOut.IsSuccessStatusCode.ShouldBeTrue($"signing the probe user out answered {(int)signedOut.StatusCode}");

        (await RenewAsync(refreshToken)).ShouldBe(("invalid_grant", "Session not active"));
    }

    private async Task ShortenSessionsAsync()
    {
        using var admin = await realm.AuthorisedAdminClientAsync(CancellationToken.None);
        var clients = await RealmProbe.ReadJsonAsync(
            admin, $"admin/realms/{RealmProbe.Realm}/clients?clientId={clientId}", CancellationToken.None);
        var uuid = clients.EnumerateArray().Single().GetProperty("id").GetString();
        await PutAsync(admin, $"clients/{uuid}", new
        {
            clientId,
            attributes = new Dictionary<string, string> { ["client.session.idle.timeout"] = ShortSessionSeconds },
        });
    }

    private async Task<(string RefreshToken, TimeSpan LivesFor)> SignInAsync()
    {
        using var response = await PostTokenAsync(new()
        {
            ["grant_type"] = "password",
            ["username"] = Username,
            ["password"] = ProbePassword,
        });
        response.StatusCode.ShouldBe(HttpStatusCode.OK, "without a sign-in there is no session to end");

        var tokens = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (tokens.GetProperty("refresh_token").GetString()!,
            TimeSpan.FromSeconds(tokens.GetProperty("refresh_expires_in").GetInt32()));
    }

    private async Task<(string? Error, string? Description)> RenewAsync(string refreshToken)
    {
        using var response = await PostTokenAsync(new()
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken,
        });
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        var refusal = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (refusal.GetProperty("error").GetString(), refusal.GetProperty("error_description").GetString());
    }

    private async Task<HttpResponseMessage> PostTokenAsync(Dictionary<string, string> form)
    {
        form["client_id"] = clientId;
        using var keycloak = aspire.CreateKeycloakClient();
        return await keycloak.PostAsync(
            $"/realms/{RealmProbe.Realm}/protocol/openid-connect/token", new FormUrlEncodedContent(form));
    }

    private static async Task PutAsync(HttpClient admin, string path, object body)
    {
        using var response = await admin.PutAsJsonAsync($"admin/realms/{RealmProbe.Realm}/{path}", body);
        response.IsSuccessStatusCode.ShouldBeTrue($"PUT {path} answered {(int)response.StatusCode}");
    }
}
