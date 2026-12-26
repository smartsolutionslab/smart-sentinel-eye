using System.Security.Claims;
using Moq;
using SmartSentinelEye.Identity.Application.KeycloakAdmin;
using SmartSentinelEye.Identity.Domain.RegisteredClient;
using SmartSentinelEye.ServiceDefaults.Authorization;
using SmartSentinelEye.ServiceDefaults.Idempotency;
using SmartSentinelEye.Shared.Kernel;
using RegisteredClientAggregate = SmartSentinelEye.Identity.Domain.RegisteredClient.RegisteredClient;

namespace SmartSentinelEye.Architecture.Tests;

/// <summary>
/// Kiosk enrolment mints a secret nothing consumes, so <c>POST /kiosks/enroll</c> is off unless a
/// deployment turns it on. The switched-on behaviour is pinned by
/// <see cref="DeviceAndKioskEndpointCharacterisationTests"/>.
/// </summary>
public class KioskEnrolmentGateEndpointTests
{
    private const string Enroll = "/kiosks/enroll";

    private static readonly Guid Subject = new("0190a0f0-0000-7000-8000-000000000001");

    private static readonly Guid Resource = new("0190a0f0-0000-7000-8000-0000000000aa");

    private static readonly string Refusal = IdentityEndpointHost.Problem(
        409,
        "KIOSK_ENROLMENT_DISABLED",
        "Kiosk enrolment is not enabled in this deployment.",
        "https://tools.ietf.org/html/rfc9110#section-15.5.10");

    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    public async Task Enrolment_that_is_not_switched_on_is_refused_without_creating_or_storing_anything(bool? configured)
    {
        await using var host = new IdentityEndpointHost(configured);

        var response = await EnrollAsync(host, key: null);

        response.Status.ShouldBe(409);
        response.Body.ShouldBe(Refusal);
        host.Keycloak.VerifyNoOtherCalls();
        host.Clients.VerifyNoOtherCalls();
        host.IdempotencyStore.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task A_keyed_enrolment_is_refused_before_the_idempotency_store_reserves_the_key()
    {
        await using var host = new IdentityEndpointHost(false);

        var response = await EnrollAsync(host, key: "key-1");

        response.Body.ShouldBe(Refusal);
        host.IdempotencyStore.VerifyNoOtherCalls();
        host.Keycloak.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task A_key_completed_while_enrolment_was_on_does_not_reveal_the_secret_again_once_it_is_off()
    {
        await using var host = new IdentityEndpointHost(false);
        host.StoreReplaysAs(Resource);
        host.Held(
            RegisteredClientIdentifier.From(Resource), "kiosk.dresden.lobby-1", ClientKind.Kiosk, "dresden", 4);

        var response = await EnrollAsync(host, key: "key-1");

        response.Body.ShouldBe(Refusal);
        response.Body.ShouldNotContain(IdentityEndpointHost.ReplayedSecret);
        host.Keycloak.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task A_caller_without_the_fab_is_refused_for_the_fab_before_learning_enrolment_is_off()
    {
        await using var host = new IdentityEndpointHost(false);
        host.GuardRefuses("dresden");

        await Should.ThrowAsync<FabAuthorizationException>(EnrollAsync(host, key: "key-1"));

        host.IdempotencyStore.VerifyNoOtherCalls();
        host.Keycloak.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task A_kiosk_can_still_be_disabled_while_enrolment_is_off()
    {
        await using var host = new IdentityEndpointHost(false);
        var held = host.Held(
            RegisteredClientIdentifier.From(Resource), "kiosk.dresden.lobby-1", ClientKind.Kiosk, "dresden", 4);
        host.Clients
            .Setup(clients => clients.GetWithinFabAsync(
                It.IsAny<FabIdentifier>(), It.IsAny<ClientId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Option<RegisteredClientAggregate>.Some(held));

        var response = await host.SendAsync(
            "DELETE",
            "/kiosks/{clientId}",
            Caller(),
            route: new Dictionary<string, string> { ["clientId"] = "kiosk.dresden.lobby-1" },
            query: "?fabId=dresden");

        response.Status.ShouldBe(200);
        host.Keycloak.Verify(
            keycloak => keycloak.DisableClientAsync("kiosk.dresden.lobby-1", It.IsAny<CancellationToken>()),
            Times.Once);
    }

    private static ClaimsPrincipal Caller() => IdentityEndpointHost.Operator(Subject, "dresden");

    private static Task<IdentityEndpointHost.HostResponse> EnrollAsync(IdentityEndpointHost host, string? key) =>
        host.SendAsync(
            "POST",
            Enroll,
            Caller(),
            bodyJson: """{"name":"lobby-1"}""",
            headers: key is null ? null : new Dictionary<string, string> { [IdempotencyHeaders.HeaderName] = key },
            query: "?fabId=dresden");
}
