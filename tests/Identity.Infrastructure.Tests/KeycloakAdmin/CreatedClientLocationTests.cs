using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SmartSentinelEye.Identity.Application.KeycloakAdmin;
using SmartSentinelEye.Identity.Infrastructure.KeycloakAdmin;
using SmartSentinelEye.Identity.Infrastructure.Tests.Fakes;

namespace SmartSentinelEye.Identity.Infrastructure.Tests.KeycloakAdmin;

public class CreatedClientLocationTests
{
    private const string Realm = "smart-sentinel-eye";
    private const string ClientId = "kiosk.munich.press-1";
    private const string ClientUuid = "22222222-2222-2222-2222-222222222222";
    private const string NewClientLocation = $"http://keycloak.test/admin/realms/{Realm}/clients/{ClientUuid}";

    [Fact]
    public async Task A_lookup_that_fails_after_the_create_does_not_fail_the_enrolment()
    {
        var keycloak = KeycloakAnswering(NewClientLocation, refusedPath: "clientId=", refusedFrom: 2);

        var credentials = await CreateAsync(keycloak);

        credentials.ClientSecret.ShouldBe("fake-fresh-secret");
    }

    [Fact]
    public async Task A_failure_after_the_create_deletes_the_client_that_the_answer_named()
    {
        var keycloak = KeycloakAnswering(NewClientLocation, refusedPath: "/service-account-user", refusedFrom: 1);

        await Should.ThrowAsync<HttpRequestException>(() => CreateAsync(keycloak));

        var last = keycloak.Requests[^1];
        last.Method.ShouldBe("DELETE");
        last.PathAndQuery.ShouldEndWith($"/clients/{ClientUuid}");
        keycloak.CountOf("clientId=").ShouldBe(1, "the answer to the create already names the client");
    }

    [Theory]
    [InlineData("http://keycloak.test/admin/realms/smart-sentinel-eye/clients/")]
    [InlineData("http://keycloak.test/somewhere/else")]
    [InlineData("/admin/realms/smart-sentinel-eye/clients/not-an-identifier")]
    public async Task A_location_that_names_no_client_falls_back_to_the_lookup(string location)
    {
        var keycloak = KeycloakAnswering(location, refusedPath: "nothing", refusedFrom: 1);

        var credentials = await CreateAsync(keycloak);

        credentials.ClientSecret.ShouldBe("fake-fresh-secret");
        keycloak.CountOf("clientId=").ShouldBe(2);
    }

    private static StubKeycloakHandler KeycloakAnswering(string location, string refusedPath, int refusedFrom)
    {
        var matching = 0;
        return new StubKeycloakHandler(EnrolmentFlow)
        {
            CreatedAt = request => request.Method == "POST" ? new Uri(location, UriKind.RelativeOrAbsolute) : null,
            Refuse = request =>
                request.PathAndQuery.Contains(refusedPath, StringComparison.Ordinal) && ++matching >= refusedFrom
                    ? HttpStatusCode.BadGateway
                    : null,
        };
    }

    private static Task<KeycloakClientCredentials> CreateAsync(StubKeycloakHandler keycloak) =>
        new HttpKeycloakAdminClient(
                new HttpClient(keycloak) { BaseAddress = new Uri("http://keycloak.test/") },
                Options.Create(new KeycloakAdminOptions { Realm = Realm }),
                NullLogger<HttpKeycloakAdminClient>.Instance)
            .CreateClientAsync(Representation(), "/fabs/munich", CancellationToken.None);

    private static KeycloakClientRepresentation Representation() =>
        new(ClientId: ClientId,
            Name: "Kiosk " + ClientId,
            ServiceAccountsEnabled: true,
            StandardFlowEnabled: false,
            DirectAccessGrantsEnabled: false,
            PublicClient: false,
            DefaultClientScopes: ["sse.streams.view"],
            OptionalClientScopes: [],
            Attributes: new Dictionary<string, string> { ["sse.kind"] = "kiosk" });

    private static string? EnrolmentFlow(StubKeycloakHandler keycloak, RecordedRequest request) => request switch
    {
        { PathAndQuery: var path } when path.Contains("clientId=", StringComparison.Ordinal) =>
            keycloak.CountOf("clientId=") == 1
                ? "[]"
                : $$"""[{"id":"{{ClientUuid}}","clientId":"{{ClientId}}"}]""",
        { PathAndQuery: var path } when path.EndsWith("/service-account-user", StringComparison.Ordinal) =>
            """{"id":"33333333-3333-3333-3333-333333333333"}""",
        { PathAndQuery: var path } when path.Contains("/group-by-path/", StringComparison.Ordinal) =>
            """{"id":"44444444-4444-4444-4444-444444444444","name":"munich","path":"/fabs/munich"}""",
        { Method: "GET", PathAndQuery: var path }
            when path.EndsWith("/role-mappings/realm", StringComparison.Ordinal) => "[]",
        { PathAndQuery: var path } when path.EndsWith("/client-secret", StringComparison.Ordinal) =>
            """{"type":"secret","value":"fake-fresh-secret"}""",
        _ => null,
    };
}
