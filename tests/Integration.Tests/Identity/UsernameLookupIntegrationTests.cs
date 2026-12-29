using System.Text.Json;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.Identity;

/// <summary>Audit rows keep only the actor's identifier, so the console asks Identity for the name behind it.</summary>
[Collection(AspireCollection.Name)]
public sealed class UsernameLookupIntegrationTests(AspireFixture aspire)
{
    private const string OperatorUsername = "op-berlin@berlin.test";

    [Fact]
    public async Task A_username_and_its_identifier_lead_to_each_other()
    {
        using var identity = await SignedInAsync();

        var found = (await UsersAsync(identity, $"/users?username={OperatorUsername}")).ShouldHaveSingleItem();
        found.Username.ShouldBe(OperatorUsername);

        var named = await UsersAsync(
            identity, $"/users/names?identifier={found.Identifier}&identifier={Guid.CreateVersion7()}");
        named.ShouldBe([found], "an identifier nobody holds is left out");
    }

    [Theory]
    [InlineData("op-berlin")]
    [InlineData("nobody@berlin.test")]
    public async Task Only_the_whole_username_finds_somebody(string username)
    {
        using var identity = await SignedInAsync();

        (await UsersAsync(identity, $"/users?username={username}")).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("/users?username=%20")]
    [InlineData("/users/names")]
    public async Task A_lookup_that_asks_for_nobody_is_refused(string path)
    {
        using var identity = await SignedInAsync();

        (await identity.GetAsync(path)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData("/users?username=op-berlin@berlin.test")]
    [InlineData("/users/names?identifier=0199a7a0-0000-7000-8000-000000000001")]
    public async Task Names_are_only_for_callers_who_may_read_the_audit_trail(string path)
    {
        using var anonymous = aspire.CreateServiceClient("identity");
        (await anonymous.GetAsync(path)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        using var withoutAuditRead = aspire.CreateServiceClient("identity");
        withoutAuditRead.DefaultRequestHeaders.Authorization = new("Bearer", await TokenWithoutScopesAsync());
        (await withoutAuditRead.GetAsync(path)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    private Task<HttpClient> SignedInAsync() =>
        aspire.CreateAuthenticatedClientAsync("identity", OperatorUsername, SeededCredentials.OpBerlin);

    private async Task<string> TokenWithoutScopesAsync()
    {
        using var keycloak = aspire.CreateKeycloakClient();
        using FormUrlEncodedContent form = new(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = RealmProbe.AdminClientId,
            ["client_secret"] = RealmProbe.AdminClientSecret,
        });
        var response = await keycloak.PostAsync($"/realms/{RealmProbe.Realm}/protocol/openid-connect/token", form);
        response.EnsureSuccessStatusCode();

        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("access_token").GetString()!;
    }

    private static async Task<User[]> UsersAsync(HttpClient identity, string path)
    {
        var response = await identity.GetAsync(path);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var users = await response.Content.ReadFromJsonAsync<JsonElement>();

        return [.. users.EnumerateArray().Select(user => new User(
            user.GetProperty("identifier").GetGuid(), user.GetProperty("username").GetString()!))];
    }

    private sealed record User(Guid Identifier, string Username);
}
