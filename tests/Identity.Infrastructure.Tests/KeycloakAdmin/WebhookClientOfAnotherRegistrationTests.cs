using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SmartSentinelEye.Identity.Application.KeycloakAdmin;
using SmartSentinelEye.Identity.Domain.RegisteredClient;
using SmartSentinelEye.Identity.Infrastructure.KeycloakAdmin;
using SmartSentinelEye.Identity.Infrastructure.Tests.Fakes;

namespace SmartSentinelEye.Identity.Infrastructure.Tests.KeycloakAdmin;

public class WebhookClientOfAnotherRegistrationTests
{
    private const string Uuid = "22222222-2222-2222-2222-222222222222";

    private static readonly WebhookIntegrationIdentifier Revoked =
        WebhookIntegrationIdentifier.From(Guid.Parse("00000000-0000-0000-0000-0000000000aa"));

    [Fact]
    public async Task The_client_of_another_registration_is_not_disabled()
    {
        var keycloak = KeycloakWithAClient("""{"sse.integrationIdentifier":"00000000-0000-0000-0000-0000000000bb"}""");

        await DisableAsync(keycloak);

        keycloak.Requests.ShouldHaveSingleItem().Method.ShouldBe("GET");
    }

    [Theory]
    [InlineData("""{"sse.integrationIdentifier":"00000000-0000-0000-0000-0000000000aa"}""")]
    [InlineData("""{"sse.kind":"webhook"}""")]
    [InlineData("null")]
    public async Task The_client_is_disabled_when_it_is_the_revoked_ones_or_may_be(string attributes)
    {
        var keycloak = KeycloakWithAClient(attributes);

        await DisableAsync(keycloak);

        keycloak.Only("PUT", $"/clients/{Uuid}").Body.ShouldBe("""{"enabled":false}""");
    }

    [Fact]
    public async Task The_secret_of_another_registrations_client_is_not_rolled()
    {
        var keycloak = KeycloakWithAClient("""{"sse.integrationIdentifier":"00000000-0000-0000-0000-0000000000bb"}""");

        await Should.ThrowAsync<KeycloakClientNotFoundException>(
            () => ClientOver(keycloak).RotateWebhookClientSecretAsync("webhook-qa", Revoked, CancellationToken.None));

        keycloak.Requests.ShouldHaveSingleItem().Method.ShouldBe("GET");
    }

    private static StubKeycloakHandler KeycloakWithAClient(string attributes) =>
        new((_, request) => request.Method == "GET"
            ? $$"""[{"id":"{{Uuid}}","clientId":"webhook-qa","enabled":true,"attributes":{{attributes}}}]"""
            : null);

    private static Task DisableAsync(StubKeycloakHandler keycloak) =>
        ClientOver(keycloak).DisableWebhookClientAsync("webhook-qa", Revoked, CancellationToken.None);

    private static HttpKeycloakAdminClient ClientOver(StubKeycloakHandler keycloak) =>
        new(new HttpClient(keycloak) { BaseAddress = new Uri("http://keycloak.test/") },
            Options.Create(new KeycloakAdminOptions { Realm = "smart-sentinel-eye" }),
            NullLogger<HttpKeycloakAdminClient>.Instance);
}
