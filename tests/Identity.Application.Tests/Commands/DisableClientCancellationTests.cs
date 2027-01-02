using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using SmartSentinelEye.Identity.Application.Commands;
using SmartSentinelEye.Identity.Application.Commands.Handlers;
using SmartSentinelEye.Identity.Application.Tests.Fakes;
using SmartSentinelEye.Identity.Domain.RegisteredClient;
using SmartSentinelEye.Identity.Domain.Tests.RegisteredClient;

namespace SmartSentinelEye.Identity.Application.Tests.Commands;

public sealed class DisableClientCancellationTests : IDisposable
{
    private static readonly DateTimeOffset Now =
        DateTimeOffset.Parse("2026-05-29T08:00:00Z", CultureInfo.InvariantCulture);
    private static readonly ClientId Client = ClientId.From("client-3");
    private static readonly FabIdentifier Munich = FabIdentifier.From("munich");

    private readonly CancellationTokenSource request = new();
    private readonly InMemoryRegisteredClientRepository inner = new();
    private readonly FakeKeycloakAdminClient keycloak = new();

    public void Dispose() => request.Dispose();

    [Fact]
    public async Task A_kiosk_disable_whose_caller_leaves_after_Keycloak_is_still_recorded()
    {
        DisableKioskCommandHandler handler = new(
            Registered(ClientKind.Kiosk), CancellingKeycloak(), new FakeClock(Now), NullLogger<DisableKioskCommandHandler>.Instance);

        await handler.HandleAsync(new DisableKioskCommand(Client, Munich), request.Token);

        inner.Clients[0].Version.Value.ShouldBe(1, "a save is what moves the version");
    }

    [Fact]
    public async Task A_device_disable_whose_caller_leaves_after_Keycloak_is_still_recorded()
    {
        DisableDeviceCommandHandler handler = new(
            Registered(ClientKind.Device), CancellingKeycloak(), new FakeClock(Now), NullLogger<DisableDeviceCommandHandler>.Instance);

        await handler.HandleAsync(new DisableDeviceCommand(Client, Munich), request.Token);

        inner.Clients[0].Version.Value.ShouldBe(1, "a save is what moves the version");
    }

    private TokenHonouringRegisteredClientRepository Registered(ClientKind kind)
    {
        inner.Seed(new RegisteredClientBuilder()
            .WithClientId(Client.Value)
            .WithKind(kind)
            .WithFab(Munich.Value)
            .WithClock(Now)
            .Build());
        return new TokenHonouringRegisteredClientRepository(inner, request, CancelPoint.Never);
    }

    private TokenHonouringKeycloakAdminClient CancellingKeycloak() =>
        new(keycloak) { AfterDisable = request.Cancel };
}
