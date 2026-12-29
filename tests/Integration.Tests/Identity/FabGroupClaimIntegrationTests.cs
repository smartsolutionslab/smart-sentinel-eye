using System.IdentityModel.Tokens.Jwt;
using System.Text.Json;
using SmartSentinelEye.Integration.Tests.Builders.Automation;
using SmartSentinelEye.Integration.Tests.Builders.CameraCatalog;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.Identity;

/// <summary>
/// Spec 013 — every <c>/rules</c> endpoint now refuses a caller who holds no
/// fab, so the realm has to actually hand out the group. Two ways it silently
/// does not: the user is in no fab group, or their client omits
/// <c>sse-groups</c> — the only scope carrying the group-membership mapper, so
/// without it a correctly-grouped principal still arrives with no
/// <c>groups</c> claim.
///
/// <para>
/// Both failures look identical from the outside (403) and neither is visible
/// in the realm file without cross-referencing two sections, which is how the
/// scenario-simulator was given the group and still could not seed. The
/// principals asserted here are the two that no other test covers: the
/// simulator's service account (dev-only, gated out of e2e) and the seeded
/// <c>operator</c> the Playwright sign-in uses. The <c>admin</c> account is
/// covered by <c>CrossFabEvaluationIntegrationTests</c>.
/// </para>
/// </summary>
[Collection(AspireCollection.Name)]
public class FabGroupClaimIntegrationTests(AspireFixture aspire)
{
    private const string FabGroup = "/fabs/munich";
    private const string GroupsClaim = "groups";

    private const string SimulatorClientId = "scenario-simulator";
    private const string SimulatorClientSecret = "dev-only-scenario-simulator-secret";

    [Fact]
    public async Task The_seeded_operator_arrives_with_its_fab_group()
    {
        GroupsOf(await OperatorTokenAsync()).ShouldContain(FabGroup);
    }

    [Fact]
    public async Task The_seeded_operator_can_author_a_rule()
    {
        // What the group is for. Before this, every /rules endpoint answered
        // the operator 403 — including the ones e2e/rules.spec.ts drives.
        var created = await AuthorRuleAsync(await OperatorTokenAsync(), null, UniqueName());

        created.StatusCode.ShouldBe(HttpStatusCode.Created, await DiagnoseAsync(created));
    }

    [Fact]
    public async Task The_scenario_simulator_service_account_arrives_with_its_fab_group()
    {
        var token = await ServiceAccountTokenAsync();

        GroupsOf(token).ShouldContain(FabGroup);
    }

    [Fact]
    public async Task The_scenario_simulator_service_account_can_read_a_camera_address_in_another_fab()
    {
        using var dresden = await aspire.CreateAuthenticatedClientAsync(
            "camera-catalog", "op-dresden@dresden.test", SeededCredentials.OpDresden);
        var address = $"rtsp://camera-sim:8554/{UniqueName()}";
        var registered = await dresden.PostAsJsonAsync(
            "/cameras", new RegisterCameraBodyBuilder().WithName(UniqueName()).WithRtspUrl(address).Build());
        registered.StatusCode.ShouldBe(HttpStatusCode.Created, await registered.Content.ReadAsStringAsync());
        var camera = await registered.Content.ReadFromJsonAsync<Guid>();

        using var simulator = aspire.CreateServiceClient("camera-catalog");
        simulator.DefaultRequestHeaders.Authorization = new("Bearer", await ServiceAccountTokenAsync());
        var read = await simulator.GetAsync($"/cameras/{camera}/address?fabId=dresden");

        read.StatusCode.ShouldBe(HttpStatusCode.OK, await read.Content.ReadAsStringAsync());
        (await read.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("rtspUrl").GetString().ShouldBe(address);
    }

    [Fact]
    public async Task The_scenario_simulator_service_account_can_seed_a_rule()
    {
        // The seeder names its fab explicitly, so this covers the guard path
        // the simulator actually takes on startup.
        var token = await ServiceAccountTokenAsync();

        var created = await AuthorRuleAsync(token, "munich", UniqueName());

        created.StatusCode.ShouldBe(HttpStatusCode.Created, await DiagnoseAsync(created));
    }

    /// <summary>
    /// The seeder's repair path rests on this: on 409 it reads the rule back to
    /// learn whether an earlier run left it in Draft. <c>GET /rules</c> — the
    /// listing — returns 500 (#1298), and it would be easy to assume the
    /// by-name read is equally broken and quietly give up on the repair. It is
    /// not, and nothing else asserts a successful read of a rule over HTTP.
    /// </summary>
    [Fact]
    public async Task A_rule_can_be_read_back_by_name_with_its_state_and_version()
    {
        var token = await ServiceAccountTokenAsync();
        var name = UniqueName();

        var created = await AuthorRuleAsync(token, "munich", name);
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await DiagnoseAsync(created));

        using var rules = aspire.CreateServiceClient("automation");
        rules.DefaultRequestHeaders.Authorization = new("Bearer", token);

        var read = await rules.GetAsync($"/rules/{name}?fabId=munich");
        read.StatusCode.ShouldBe(HttpStatusCode.OK, await DiagnoseAsync(read));

        var rule = await read.Content.ReadFromJsonAsync<JsonElement>();
        rule.GetProperty("state").GetString().ShouldBe("Draft");
        rule.GetProperty("version").GetInt32().ShouldBe(0);
    }

    private async Task<HttpResponseMessage> AuthorRuleAsync(string token, string? fabId, string name)
    {
        using var rules = aspire.CreateServiceClient("automation");
        rules.DefaultRequestHeaders.Authorization = new("Bearer", token);

        var path = fabId is null ? "/rules" : $"/rules?fabId={fabId}";

        var rule = new CreateRuleBodyBuilder()
            .WithName(name)
            .WithTriggerSource("plc")
            .WithTriggerKind("PlcCycleStart")
            .WithPredicate("$.payload.cycleTime <= 30")
            .WithActionType("SetVariableValue")
            .WithVariableName("oeeLine1")
            .WithValueExpression("100 - $.payload.cycleTime * 2")
            .WithOverlayIdentifier((Guid?)null)
            .WithDurationMs((int?)null)
            .Build();

        return await rules.PostAsJsonAsync(path, rule);
    }

    private static string UniqueName() => $"r-{Guid.NewGuid():N}"[..12];

    /// <summary>
    /// management-web reads the operator's fabs from the **ID** token, not the
    /// access token, so the fab selector it shows a multi-fab operator rests on
    /// the <c>sse-groups</c> mapper emitting into both (#1303).
    ///
    /// <para>
    /// Nothing else would catch <c>id.token.claim</c> reverting to false. The
    /// e2e spec signs in as a single-fab operator, who is never shown the
    /// selector either way, and the unit tests mock the claim outright — so
    /// the UI would silently stop offering a choice and start being refused by
    /// the server instead.
    /// </para>
    /// </summary>
    [Fact]
    public async Task The_operators_ID_token_carries_the_fab_group_too()
    {
        using var keycloak = aspire.CreateKeycloakClient();

        using FormUrlEncodedContent form = new(new Dictionary<string, string>
        {
            ["grant_type"] = "password",
            ["client_id"] = AspireFixture.PersonaClientId,
            ["client_secret"] = AspireFixture.PersonaClientSecret,
            ["username"] = "operator",
            ["password"] = SeededCredentials.Operator,
            ["scope"] = "openid",
        });

        var response = await keycloak.PostAsync(
            "/realms/smart-sentinel-eye/protocol/openid-connect/token", form);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());

        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();
        var identityToken = payload.GetProperty("id_token").GetString()!;

        GroupsOf(identityToken).ShouldContain(FabGroup);
    }

    /// <summary>
    /// Signs in as the seeded operator through <c>management-web</c> — the
    /// client <c>apps/management-web/src/app/auth.ts</c> actually configures
    /// (spec 200, issue #2279). <c>sse-groups</c> and <c>sse-identity</c> (the
    /// <c>sub</c> mapper) are both default client scopes of
    /// <c>management-web</c>, applied whether or not requested.
    /// </summary>
    private Task<string> OperatorTokenAsync() =>
        aspire.GetAccessTokenForClientAsync(
            AspireFixture.PersonaClientId, "operator", SeededCredentials.Operator, "openid",
            AspireFixture.PersonaClientSecret);

    /// <summary>
    /// The client_credentials grant the simulator worker uses. Not on the
    /// fixture: it is the only service account any test needs a token for, and
    /// the secret is the dev-only one from the realm.
    /// </summary>
    private async Task<string> ServiceAccountTokenAsync()
    {
        using var keycloak = aspire.CreateKeycloakClient();

        using FormUrlEncodedContent form = new(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = SimulatorClientId,
            ["client_secret"] = SimulatorClientSecret,
        });

        var response = await keycloak.PostAsync(
            "/realms/smart-sentinel-eye/protocol/openid-connect/token", form);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());

        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();

        return payload.GetProperty("access_token").GetString()!;
    }

    private static IReadOnlyList<string> GroupsOf(string token)
    {
        JwtSecurityTokenHandler handler = new() { MapInboundClaims = false };

        return
        [
            .. handler.ReadJwtToken(token).Claims
                .Where(claim => string.Equals(claim.Type, GroupsClaim, StringComparison.Ordinal))
                .Select(claim => claim.Value),
        ];
    }

    private Task<string> DiagnoseAsync(HttpResponseMessage response) =>
        aspire.DiagnoseAsync("automation", response);
}
