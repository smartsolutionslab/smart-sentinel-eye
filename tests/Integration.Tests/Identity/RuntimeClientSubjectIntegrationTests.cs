using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using SmartSentinelEye.Integration.Tests.Builders.EventIngestion;
using SmartSentinelEye.Integration.Tests.Builders.Identity;
using SmartSentinelEye.Integration.Tests.Builders.StreamDistribution;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.Identity;

[Collection(AspireCollection.Name)]
public class RuntimeClientSubjectIntegrationTests(AspireFixture aspire)
{
    private const string Fab = "munich";
    private readonly RealmProbe realm = new(aspire);

    [Fact]
    public async Task An_enrolled_kiosks_token_names_its_own_service_account_as_its_subject()
    {
        using var identity = await aspire.CreateAdminClientAsync("identity");
        (var clientId, var clientSecret) = await EnrollKioskAsync(identity);

        var token = await ClientCredentialsTokenAsync(clientId, clientSecret);

        await AssertNamesItsServiceAccountAsync(token, clientId);
    }

    [Fact]
    public async Task An_enrolled_kiosks_token_is_admitted_by_the_whep_gate_and_a_tampered_one_is_not()
    {
        using var identity = await aspire.CreateAdminClientAsync("identity");
        (var clientId, var clientSecret) = await EnrollKioskAsync(identity);
        var token = await ClientCredentialsTokenAsync(clientId, clientSecret);

        (await StreamsAuthorizeStatusAsync(token)).ShouldBe(
            HttpStatusCode.OK,
            "the enrolled kiosk's token must be admitted by /streams/authorize; a token without sub is "
            + "rejected as TokenRejected and MediaMTX then refuses every WHEP session.");
        (await StreamsAuthorizeStatusAsync(Tamper(token))).ShouldBe(
            HttpStatusCode.Unauthorized,
            "the control: a token with a changed signature must be refused, otherwise the 200 above "
            + "could come from an open gate.");
    }

    [Fact]
    public async Task An_enrolled_kiosks_keyed_event_write_is_attributed_rather_than_refused()
    {
        using var identity = await aspire.CreateAdminClientAsync("identity");
        (var clientId, var clientSecret) = await EnrollKioskAsync(identity);
        var token = await ClientCredentialsTokenAsync(clientId, clientSecret);

        var response = await KeyedManualEventAsync(token);

        response.StatusCode.ShouldBe(
            HttpStatusCode.Created,
            "a keyed write is attributed to the caller's sub; a token without a GUID sub answers 401 "
            + $"from ToOperatorIdentifier. Body: {await response.Content.ReadAsStringAsync()}");
    }

    [Fact]
    public async Task A_registered_devices_token_names_its_own_service_account_as_its_subject()
    {
        using var identity = await aspire.CreateAdminClientAsync("identity");
        (var clientId, var clientSecret) = await RegisterDeviceAsync(identity);

        var token = await ClientCredentialsTokenAsync(clientId, clientSecret);

        await AssertNamesItsServiceAccountAsync(token, clientId);
    }

    [Fact]
    public async Task A_rotated_webhook_clients_token_names_its_own_service_account_as_its_subject()
    {
        (var clientId, var clientSecret) = await RotatedWebhookClientAsync();

        var token = await ClientCredentialsTokenAsync(clientId, clientSecret);

        await AssertNamesItsServiceAccountAsync(token, clientId);
    }

    [Fact]
    public async Task A_rotated_webhook_clients_keyed_event_write_is_attributed_rather_than_refused()
    {
        (var clientId, var clientSecret) = await RotatedWebhookClientAsync();
        var token = await ClientCredentialsTokenAsync(clientId, clientSecret);

        var response = await KeyedManualEventAsync(token);

        response.StatusCode.ShouldBe(
            HttpStatusCode.Created,
            "a keyed write is attributed to the caller's sub; a token without a GUID sub answers 401 "
            + $"from ToOperatorIdentifier. Body: {await response.Content.ReadAsStringAsync()}");
    }

    private async Task AssertNamesItsServiceAccountAsync(string token, string clientId)
    {
        var claims = ClaimsOf(token);

        claims.TryGetProperty("sub", out var sub).ShouldBeTrue(
            $"'{clientId}' was created at runtime and its token carries no sub; WHEP admission and "
            + "attributed writes both depend on it.");
        Guid.TryParse(sub.GetString(), out var subject).ShouldBeTrue("sub must be a GUID");
        subject.ShouldNotBe(Guid.Empty);
        sub.GetString().ShouldBe(
            await ServiceAccountUserIdAsync(clientId),
            "sub must name the client's own service-account user, not another holder.");
        claims.GetProperty("azp").GetString().ShouldBe(clientId);
    }

    private async Task<string> ServiceAccountUserIdAsync(string clientId)
    {
        using var admin = await realm.AuthorisedAdminClientAsync(CancellationToken.None);
        var clients = await RealmProbe.ReadJsonAsync(
            admin,
            $"admin/realms/{RealmProbe.Realm}/clients?clientId={Uri.EscapeDataString(clientId)}",
            CancellationToken.None);
        var uuid = clients.EnumerateArray().First().GetProperty("id").GetString();
        var serviceAccount = await RealmProbe.ReadJsonAsync(
            admin,
            $"admin/realms/{RealmProbe.Realm}/clients/{uuid}/service-account-user",
            CancellationToken.None);

        return serviceAccount.GetProperty("id").GetString()!;
    }

    private static async Task<(string ClientId, string ClientSecret)> EnrollKioskAsync(HttpClient identity)
    {
        var name = $"t508-kiosk-{Guid.CreateVersion7():N}";

        var enrolled = await IdentityRequests.EnrollKioskAsync(
            identity,
            name,
            Fab,
            CancellationToken.None);
        enrolled.StatusCode.ShouldBe(HttpStatusCode.Created, await enrolled.Content.ReadAsStringAsync());

        var body = await enrolled.Content.ReadFromJsonAsync<JsonElement>();
        return (body.GetProperty("clientId").GetString()!, body.GetProperty("clientSecret").GetString()!);
    }

    private static async Task<(string ClientId, string ClientSecret)> RegisterDeviceAsync(HttpClient identity)
    {
        var registration = new RegisterDeviceBodyBuilder()
            .WithDeviceType("plc")
            .WithDeviceIdentifier($"t508-{Guid.CreateVersion7():N}")
            .Build();
        var registered = await IdentityRequests.RegisterDeviceAsync(
            identity,
            registration,
            Fab,
            null,
            CancellationToken.None);
        registered.StatusCode.ShouldBe(HttpStatusCode.Created, await registered.Content.ReadAsStringAsync());

        var body = await registered.Content.ReadFromJsonAsync<JsonElement>();
        return (body.GetProperty("clientId").GetString()!, body.GetProperty("clientSecret").GetString()!);
    }

    private async Task<(string ClientId, string ClientSecret)> RotatedWebhookClientAsync()
    {
        using var events = await aspire.CreateAdminClientAsync("event-ingestion");
        using var identity = await aspire.CreateAdminClientAsync("identity");
        var name = $"t508-hook-{Guid.CreateVersion7():N}";

        var registered = await events.PostAsJsonAsync(
            "/webhook-integrations",
            new RegisterWebhookIntegrationBodyBuilder().WithName(name).WithDefaultKind("WebhookAlarm").Build());
        registered.StatusCode.ShouldBe(HttpStatusCode.Created, await registered.Content.ReadAsStringAsync());

        using HttpRequestMessage request = new(HttpMethod.Post, $"/webhook-integrations/{name}/rotate")
        {
            Content = JsonContent.Create(new RotateWebhookIntegrationBodyBuilder().WithFabId(Fab).Build()),
        };
        request.Headers.TryAddWithoutValidation("If-None-Match", "*");

        var rotated = await identity.SendAsync(request);
        rotated.StatusCode.ShouldBe(HttpStatusCode.OK, await rotated.Content.ReadAsStringAsync());

        var body = await rotated.Content.ReadFromJsonAsync<JsonElement>();
        return (body.GetProperty("clientId").GetString()!, body.GetProperty("clientSecret").GetString()!);
    }

    private async Task<string> ClientCredentialsTokenAsync(string clientId, string clientSecret)
    {
        using var keycloak = aspire.CreateKeycloakClient();
        using FormUrlEncodedContent form = new(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = clientId,
            ["client_secret"] = clientSecret,
        });

        var response = await keycloak.PostAsync(
            $"/realms/{RealmProbe.Realm}/protocol/openid-connect/token",
            form);
        response.EnsureSuccessStatusCode();

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("access_token").GetString()!;
    }

    private async Task<HttpStatusCode> StreamsAuthorizeStatusAsync(string token)
    {
        var response = await aspire.StreamDistribution.PostAsJsonAsync(
            "/streams/authorize",
            new AuthorizeStreamBodyBuilder().WithToken(token).WithPath($"cam-{Guid.CreateVersion7()}").WithAction("read").Build());
        return response.StatusCode;
    }

    private async Task<HttpResponseMessage> KeyedManualEventAsync(string token)
    {
        using var events = aspire.CreateServiceClient("event-ingestion");
        using HttpRequestMessage request = new(HttpMethod.Post, $"/events/manual?fabId={Fab}")
        {
            Content = JsonContent.Create(new IngestManualEventBodyBuilder()
                .WithDeviceId("t508-device")
                .WithKind($"Subject{Guid.NewGuid():N}"[..20])
                .WithOccurredAt(DateTimeOffset.UtcNow)
                .WithNote("runtime client subject probe")
                .Build()),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.TryAddWithoutValidation("Idempotency-Key", Guid.NewGuid().ToString());

        return await events.SendAsync(request);
    }

    private static JsonElement ClaimsOf(string token)
    {
        var payload = token.Split('.')[1].Replace('-', '+').Replace('_', '/');
        payload = payload.PadRight(payload.Length + ((4 - (payload.Length % 4)) % 4), '=');
        return JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(payload))).RootElement.Clone();
    }

    private static string Tamper(string token)
    {
        // A middle character: the last base64url character of a signature carries unused padding bits.
        var index = token.Length - 10;
        var replacement = token[index] == 'A' ? 'B' : 'A';
        return string.Concat(token.AsSpan(0, index), replacement.ToString(), token.AsSpan(index + 1));
    }
}
