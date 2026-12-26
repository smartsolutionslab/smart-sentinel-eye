using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SmartSentinelEye.Identity.Infrastructure.KeycloakAdmin;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.Identity;

/// <summary>
/// Asks the running provider directly, over the Admin API, using the same
/// <c>identity-admin</c> service account Identity itself presents.
///
/// <para>
/// Deliberately not routed through <c>IKeycloakAdminClient</c>: a test that both
/// acts and observes through the code under test cannot tell a working sweep
/// from a lying client. Planting is done here too, and <b>directly</b> — a
/// client created through <c>POST /kiosks</c> is stripped by enrolment itself,
/// so it could never stand for the residue a failed enrolment leaves behind.
/// </para>
///
/// <para>
/// <see cref="KioskInheritedPrivilegeIntegrationTests"/> and
/// <see cref="KioskPrivilegeSweepStartupIntegrationTests"/> both call this class
/// rather than keeping their own copies of the admin credentials, the token
/// client and the role reads (spec 137). One shape in
/// <see cref="KioskInheritedPrivilegeIntegrationTests"/> is deliberately
/// <b>not</b> folded in: its <c>CreateAdminClient</c> builds a
/// delegating-handler client, which is a different shape from
/// <see cref="AuthorisedAdminClientAsync"/> below, not a duplicate of it.
/// </para>
///
/// <para>
/// The client-delete loop <b>is</b> folded — closing issue #2182's row 8. The
/// two copies were already the same shape; spec 189 asked whether asserting
/// the DELETE in <see cref="KioskInheritedPrivilegeIntegrationTests"/>' own
/// copy would turn it red before collapsing them. CI run 35503359310
/// (PR #2463) answered green for both the enrolment-created and the
/// directly-created populations, which licensed deleting the Kiosk copy and
/// pointing both call sites at <see cref="DeleteAsync"/> below.
/// </para>
///
/// <para>
/// <c>KeycloakAdminTokenProviderTests</c> and <c>MqttAudienceIntegrationTests</c>
/// read the three constants below rather than keeping their own copies
/// (spec 191). Neither calls <see cref="AuthorisedAdminClientAsync"/>:
/// <c>KeycloakAdminTokenProviderTests</c> is the test of
/// <see cref="KeycloakAdminTokenProvider"/>, which that helper constructs
/// internally, so routing through it would make the test act and observe
/// through its own subject.
/// </para>
/// </summary>
public sealed class RealmProbe(AspireFixture aspire)
{
    public const string Realm = "smart-sentinel-eye";
    public const string AdminClientId = "identity-admin";
    public const string AdminClientSecret = "dev-only-identity-admin-secret";

    /// <summary>The privilege that lets a grant outlive the session that issued it.</summary>
    public const string LongLivedCredentialPrivilege = "offline_access";

    /// <summary>
    /// Creates a client the way nothing in this system creates one — straight
    /// at the provider, so no enrolment step strips it on the way in.
    /// </summary>
    public async Task PlantAsync(
        string clientId,
        IReadOnlyDictionary<string, string> attributes,
        CancellationToken cancellationToken)
    {
        using var admin = await AuthorisedAdminClientAsync(cancellationToken);

        var created = await admin.PostAsJsonAsync(
            $"admin/realms/{Realm}/clients",
            new
            {
                clientId,
                enabled = true,
                publicClient = false,
                serviceAccountsEnabled = true,
                standardFlowEnabled = false,
                attributes,
            },
            cancellationToken);

        created.IsSuccessStatusCode.ShouldBeTrue(
            $"planting '{clientId}' failed with {(int)created.StatusCode}; without it the "
            + "assertions below prove nothing");
    }

    /// <summary>
    /// Plants a public, password-grant-only client with exactly the given
    /// default client scopes — the shape spec 286 needs to reproduce a token
    /// of a chosen scope set without depending on any specific realm client
    /// still holding it. Modeled on
    /// <c>EventTypeRegistryAuthorizationIntegrationTests.PlantEventSourceClientAsync</c>,
    /// which keeps its own private copy (ADR-0036 — a second call site is not
    /// yet a reason to widen it).
    /// </summary>
    public async Task PlantPasswordGrantClientAsync(
        string clientId,
        IReadOnlyList<string> defaultClientScopes,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<string, string>? attributes = null)
    {
        using var admin = await AuthorisedAdminClientAsync(cancellationToken);

        var created = await admin.PostAsJsonAsync(
            $"admin/realms/{Realm}/clients",
            new
            {
                clientId,
                enabled = true,
                publicClient = true,
                standardFlowEnabled = false,
                serviceAccountsEnabled = false,
                directAccessGrantsEnabled = true,
                defaultClientScopes,
                optionalClientScopes = Array.Empty<string>(),
                attributes = attributes ?? new Dictionary<string, string>(),
            },
            cancellationToken);

        created.IsSuccessStatusCode.ShouldBeTrue(
            $"planting '{clientId}' failed with {(int)created.StatusCode}; without it the "
            + "assertions below prove nothing");
    }

    /// <summary>
    /// What the provider says the client's service account effectively holds —
    /// composites resolved, which is what actually decides whether a long-lived
    /// grant is issued.
    /// </summary>
    public async Task<IReadOnlyList<string>> EffectiveRealmRolesAsync(
        string clientId, CancellationToken cancellationToken)
    {
        using var admin = await AuthorisedAdminClientAsync(cancellationToken);

        var clients = await ReadJsonAsync(
            admin, $"admin/realms/{Realm}/clients?clientId={Uri.EscapeDataString(clientId)}", cancellationToken);
        var uuid = clients.EnumerateArray().First().GetProperty("id").GetString()!;

        var serviceAccount = await ReadJsonAsync(
            admin, $"admin/realms/{Realm}/clients/{uuid}/service-account-user", cancellationToken);

        return await CompositeRealmRolesAsync(
            admin, serviceAccount.GetProperty("id").GetString()!, cancellationToken);
    }

    /// <summary>
    /// What the provider says a <b>user</b> account effectively holds —
    /// composites resolved, the same as <see cref="EffectiveRealmRolesAsync"/>
    /// but looked up by username rather than client id.
    /// </summary>
    public async Task<IReadOnlyList<string>> EffectiveRealmRolesOfUserAsync(
        string username, CancellationToken cancellationToken)
    {
        using var admin = await AuthorisedAdminClientAsync(cancellationToken);

        var users = await ReadJsonAsync(
            admin,
            $"admin/realms/{Realm}/users?username={Uri.EscapeDataString(username)}&exact=true",
            cancellationToken);
        var id = users.EnumerateArray().First().GetProperty("id").GetString()!;

        return await CompositeRealmRolesAsync(admin, id, cancellationToken);
    }

    /// <summary>
    /// Removes the probe, and <b>says so when it cannot</b>.
    ///
    /// <para>
    /// The unchecked <c>DeleteAsync</c> this replaces is the same shape as the
    /// defect issue #2166 reports in <c>TryDeleteClientAsync</c>: a DELETE
    /// answering 404, 409 or 500 leaves the client behind and nothing reports
    /// it. Here that would leave a client stamped <c>sse.kind=kiosk</c> in the
    /// realm the next test in this collection sweeps — a residue the suite
    /// planted itself, indistinguishable from one it is meant to find.
    /// </para>
    ///
    /// <para>
    /// All five call sites are <c>finally</c>/cleanup blocks, so a throw here
    /// replaces a failure from the body. That is the accepted cost: a cleanup that failed
    /// silently is how a suite starts lying about the realm it runs against,
    /// and the message below names the client and the status.
    /// </para>
    /// </summary>
    public async Task DeleteAsync(string clientId, CancellationToken cancellationToken)
    {
        using var admin = await AuthorisedAdminClientAsync(cancellationToken);

        var clients = await ReadJsonAsync(
            admin, $"admin/realms/{Realm}/clients?clientId={Uri.EscapeDataString(clientId)}", cancellationToken);
        foreach (var client in clients.EnumerateArray())
        {
            var deleted = await admin.DeleteAsync(
                $"admin/realms/{Realm}/clients/{client.GetProperty("id").GetString()}", cancellationToken);

            deleted.IsSuccessStatusCode.ShouldBeTrue(
                $"removing probe client '{clientId}' answered {(int)deleted.StatusCode}; it is still "
                + "in the realm, stamped as this suite planted it, and the next pass over this "
                + "realm will read it as residue it did not create");
        }
    }

    /// <summary>
    /// The master realm's bootstrap <c>admin</c>/<c>admin-cli</c> account: the
    /// observer for reads <c>identity-admin</c> is not privileged for
    /// (<c>view-realm</c>), so the subject's own credential is never the one
    /// that reports on it (spec 440 A-3). Same route as
    /// <c>BruteForceLockoutIntegrationTests.MasterRealmAdminClientAsync</c>.
    /// </summary>
    public async Task<HttpClient> MasterRealmAdminClientAsync(CancellationToken cancellationToken)
    {
        using var tokenClient = aspire.CreateKeycloakClient();
        Dictionary<string, string> form = new()
        {
            ["grant_type"] = "password",
            ["client_id"] = "admin-cli",
            ["username"] = "admin",
            ["password"] = "testkeycloak",
        };

        using var response = await tokenClient.PostAsync(
            "/realms/master/protocol/openid-connect/token",
            new FormUrlEncodedContent(form),
            cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        response.IsSuccessStatusCode.ShouldBeTrue(
            $"minting a master-realm admin-cli token failed with {(int)response.StatusCode}; body: {body}");

        using var document = JsonDocument.Parse(body);
        var admin = aspire.CreateKeycloakClient();
        admin.DefaultRequestHeaders.Authorization = new("Bearer", document.RootElement.GetProperty("access_token").GetString()!);
        return admin;
    }

    /// <summary>The names in the realm's default composite, read as the master admin.</summary>
    public async Task<IReadOnlyList<string>> DefaultCompositeMembersAsync(CancellationToken cancellationToken)
    {
        using var admin = await MasterRealmAdminClientAsync(cancellationToken);
        var members = await ReadJsonAsync(
            admin, $"admin/realms/{Realm}/roles/default-roles-{Realm}/composites", cancellationToken);

        return [.. members.EnumerateArray()
            .Select(role => role.GetProperty("name").GetString() ?? string.Empty)
            .Order(StringComparer.Ordinal)];
    }

    /// <summary>Creates a person account straight at the provider and returns its identifier.</summary>
    public async Task<string> CreateUserAsync(string username, CancellationToken cancellationToken)
    {
        using var admin = await AuthorisedAdminClientAsync(cancellationToken);

        var created = await admin.PostAsJsonAsync(
            $"admin/realms/{Realm}/users", new { username, enabled = true }, cancellationToken);
        created.IsSuccessStatusCode.ShouldBeTrue($"creating user '{username}' answered {(int)created.StatusCode}");

        var users = await ReadJsonAsync(
            admin,
            $"admin/realms/{Realm}/users?username={Uri.EscapeDataString(username)}&exact=true",
            cancellationToken);
        return users.EnumerateArray().First().GetProperty("id").GetString()!;
    }

    public async Task DeleteUserAsync(string userId, CancellationToken cancellationToken)
    {
        using var admin = await AuthorisedAdminClientAsync(cancellationToken);

        var deleted = await admin.DeleteAsync($"admin/realms/{Realm}/users/{userId}", cancellationToken);
        deleted.IsSuccessStatusCode.ShouldBeTrue(
            $"removing probe user '{userId}' answered {(int)deleted.StatusCode}; it is still in the realm");
    }

    public async Task<HttpClient> AuthorisedAdminClientAsync(CancellationToken cancellationToken)
    {
        var http = aspire.CreateKeycloakClient();
        KeycloakAdminOptions options = new()
        {
            BaseUrl = http.BaseAddress!.ToString(),
            Realm = Realm,
            AdminClientId = AdminClientId,
            AdminClientSecret = AdminClientSecret,
        };

        // One client, not two: the mint happens before the bearer header is
        // attached below, so the token provider can borrow the same one the
        // caller will use and dispose. A second client here was created per
        // call and never disposed.
        KeycloakAdminTokenProvider tokens = new(
            new FakeHttpClientFactory(http),
            Options.Create(options),
            TimeProvider.System,
            NullLogger<KeycloakAdminTokenProvider>.Instance);

        var token = await tokens.GetAccessTokenAsync(cancellationToken);
        http.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return http;
    }

    public static async Task<JsonElement> ReadJsonAsync(
        HttpClient admin, string url, CancellationToken cancellationToken)
    {
        var response = await admin.GetAsync(url, cancellationToken);
        response.EnsureSuccessStatusCode();

        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync(cancellationToken));
        return document.RootElement.Clone();
    }

    private static async Task<IReadOnlyList<string>> CompositeRealmRolesAsync(
        HttpClient admin, string userId, CancellationToken cancellationToken)
    {
        var roles = await ReadJsonAsync(
            admin, $"admin/realms/{Realm}/users/{userId}/role-mappings/realm/composite", cancellationToken);

        return roles.EnumerateArray()
            .Select(role => role.GetProperty("name").GetString() ?? string.Empty)
            .ToArray();
    }
}
