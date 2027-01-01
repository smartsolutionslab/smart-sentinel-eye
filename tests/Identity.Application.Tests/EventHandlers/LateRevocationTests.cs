using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SmartSentinelEye.Identity.Application.Commands.Handlers;
using SmartSentinelEye.Identity.Application.EventHandlers;
using SmartSentinelEye.Identity.Application.KeycloakAdmin;
using SmartSentinelEye.Identity.Application.Tests.Fakes;
using SmartSentinelEye.Identity.Domain.RegisteredClient;
using SmartSentinelEye.Identity.Domain.Tests.RegisteredClient;
using SmartSentinelEye.Shared.Contracts;
using SmartSentinelEye.Shared.Contracts.EventIngestion;
using RegisteredClientAggregate = SmartSentinelEye.Identity.Domain.RegisteredClient.RegisteredClient;

namespace SmartSentinelEye.Identity.Application.Tests.EventHandlers;

/// <summary>
/// Two messages disable a webhook client, and either can arrive after its name was registered again. It must then leave
/// the new client alone. Whenever it is not certain that the client is another one's, it must still disable it.
/// </summary>
public class LateRevocationTests
{
    private const string Revocation = "revocation";
    private const string Retry = "retry of a failed disable";

    private static readonly FakeClock Clock =
        new(DateTimeOffset.Parse("2026-05-29T08:00:00Z", CultureInfo.InvariantCulture));

    private static readonly FabIdentifier Munich = FabIdentifier.From("munich");

    private static readonly Guid First = Guid.CreateVersion7();

    private static readonly Guid Second = Guid.CreateVersion7();

    private readonly InMemoryRegisteredClientRepository clients = new();
    private readonly FakeKeycloakAdminClient keycloak = new();
    private readonly CapturingLogger<WebhookIntegrationRevokedIntegrationEventHandler> revocationLog = new();
    private readonly CapturingLogger<WebhookClientRaceDisableFailedHandler> retryLog = new();

    [Theory]
    [InlineData(Revocation)]
    [InlineData(Retry)]
    public async Task A_message_about_an_earlier_registration_leaves_the_new_client_enabled(string message)
    {
        var client = await GivenAClientOfAsync(Second);

        await DeliverAsync(message, First);

        client.DisabledAt.ShouldBeNull();
        keycloak.Enabled.ShouldContain("webhook-qa");
    }

    [Theory]
    [InlineData(Revocation)]
    [InlineData(Retry)]
    public async Task A_skipped_disable_is_logged_with_the_name_and_the_fab(string message)
    {
        await GivenAClientOfAsync(Second);

        await DeliverAsync(message, First);

        var entry = revocationLog.Entries.Concat(retryLog.Entries).ShouldHaveSingleItem();
        entry.Level.ShouldBe(LogLevel.Information);
        entry.Message.ShouldContain("belongs to another registration");
        entry.Field("Name").ShouldBe("qa");
        entry.Field("Fab").ShouldBe("munich");
    }

    [Theory]
    [InlineData(Revocation, true, true)]
    [InlineData(Revocation, true, false)]
    [InlineData(Revocation, false, true)]
    [InlineData(Revocation, false, false)]
    [InlineData(Retry, true, true)]
    [InlineData(Retry, true, false)]
    [InlineData(Retry, false, true)]
    [InlineData(Retry, false, false)]
    public async Task The_client_is_disabled_when_it_is_the_revoked_ones_or_may_be(
        string message,
        bool messageNamesTheRegistration,
        bool clientIsAssigned)
    {
        var client = await GivenAClientOfAsync(clientIsAssigned ? First : null);

        await DeliverAsync(message, messageNamesTheRegistration ? First : null);

        client.DisabledAt.ShouldNotBeNull();
        keycloak.Enabled.ShouldBeEmpty();
    }

    private async Task<RegisteredClientAggregate> GivenAClientOfAsync(Guid? registration)
    {
        var clientId = ClientId.From("webhook-qa");
        var client = new RegisteredClientBuilder()
            .WithClientId(clientId)
            .WithKind(ClientKind.WebhookIntegration)
            .WithFab(Munich)
            .WithClock(Clock.UtcNow)
            .Build();
        if (registration is { } assigned)
        {
            client.AssignTo(WebhookIntegrationIdentifier.From(assigned));
        }

        clients.Seed(client);
        await keycloak.CreateClientAsync(
            RuntimeKeycloakClient.ForWebhook(clientId, "qa", Munich), "/fabs/munich", CancellationToken.None);
        return client;
    }

    private Task DeliverAsync(string message, Guid? registration)
    {
        DisableWebhookClientCommandHandler disabling =
            new(clients, keycloak, Clock, NullLogger<DisableWebhookClientCommandHandler>.Instance);
        EventMetadata metadata = new(Guid.CreateVersion7(), Clock.UtcNow, "munich", Actor: null);
        return message == Revocation
            ? new WebhookIntegrationRevokedIntegrationEventHandler(disabling, revocationLog)
                .Handle(new WebhookIntegrationRevokedV1("qa", Clock.UtcNow, metadata, registration))
            : new WebhookClientRaceDisableFailedHandler(disabling, retryLog)
                .Handle(new WebhookClientRaceDisableFailed("qa", "munich", registration));
    }
}
