using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using SmartSentinelEye.Identity.Application.Commands;
using SmartSentinelEye.Identity.Application.Commands.Handlers;
using SmartSentinelEye.Identity.Application.KeycloakAdmin;
using SmartSentinelEye.Identity.Application.Tests.Fakes;
using SmartSentinelEye.Identity.Application.WebhookIntegrations;
using SmartSentinelEye.Identity.Domain.RegisteredClient;
using SmartSentinelEye.Identity.Domain.Tests.RegisteredClient;
using SmartSentinelEye.Shared.Contracts.Identity;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Identity.Application.Tests.Commands;

public class RotateWebhookClientLostDisableTests
{
    private const string WebhookClient = "webhook-qa";

    private static readonly FabIdentifier Munich = FabIdentifier.From("munich");

    private static readonly FakeClock Clock =
        new(DateTimeOffset.Parse("2026-12-24T08:00:00Z", CultureInfo.InvariantCulture));

    private readonly InMemoryRegisteredClientRepository repository = new();
    private readonly FakeKeycloakAdminClient keycloak = new();
    private readonly FakeWebhookIntegrationStatusLookup status = new();
    private readonly FakeEventBus bus = new();
    private readonly CapturingLogger<RotateWebhookClientCommandHandler> logger = new();

    [Fact]
    public async Task A_revoke_that_disables_the_client_while_its_secret_rolls_leaves_it_disabled()
    {
        await SeedEnabledClientAsync();
        keycloak.WhileSecretRolls = RevokeAsync;

        await RotateAsync();

        repository.Clients.ShouldHaveSingleItem().DisabledAt.ShouldNotBeNull("control: the revoke disabled the row");
        keycloak.Enabled.ShouldNotContain(WebhookClient, "the integration is revoked, so its rolled secret must not work");
    }

    [Fact]
    public async Task A_revoke_that_lands_after_the_secret_rolled_leaves_the_client_disabled()
    {
        await SeedEnabledClientAsync();
        status.EnqueueStatuses(WebhookIntegrationStatus.Active, WebhookIntegrationStatus.Revoked);

        await RotateAsync();

        keycloak.Enabled.ShouldNotContain(WebhookClient);
    }

    [Fact]
    public async Task A_repeated_disable_that_fails_is_logged_and_the_rotation_is_not_announced()
    {
        await SeedEnabledClientAsync();
        keycloak.WhileSecretRolls = async () =>
        {
            await RevokeAsync();
            keycloak.FailNextDisableWith = new HttpRequestException("Keycloak 503 on disable");
        };

        await RotateAsync();

        logger.Named("CouldNotRepeatDisableAfterSecretRoll").ShouldHaveSingleItem();
        bus.Published.OfType<WebhookIntegrationRotatedV1>().ShouldBeEmpty();
    }

    private async Task RevokeAsync()
    {
        status.Status = WebhookIntegrationStatus.Revoked;
        var disabled = await DisableHandler()
            .HandleAsync(new DisableWebhookClientCommand(ClientId.From(WebhookClient), Munich), CancellationToken.None);
        disabled.IsSuccess.ShouldBeTrue();
        keycloak.Enabled.ShouldNotContain(WebhookClient, "control: Keycloak accepted the disable");
    }

    private async Task RotateAsync()
    {
        RotateWebhookClientCommandHandler handler = new(
            repository,
            keycloak,
            status,
            bus,
            new NoOpTransactionalCommit(),
            Clock,
            DisableHandler(),
            TimeProvider.System,
            logger);
        RotateWebhookClientCommand command = new(
            "qa", Munich, OperatorIdentifier.From(Guid.CreateVersion7()), Option<int>.Some(3));

        var rotated = await handler.HandleAsync(command, CancellationToken.None);

        rotated.IsSuccess.ShouldBeTrue("control: the caller receives a new secret");
    }

    private DisableWebhookClientCommandHandler DisableHandler() =>
        new(repository, keycloak, Clock, NullLogger<DisableWebhookClientCommandHandler>.Instance);

    private async Task SeedEnabledClientAsync()
    {
        var clientId = ClientId.From(WebhookClient);
        repository.Seed(
            new RegisteredClientBuilder()
                .WithClientId(clientId)
                .WithKind(ClientKind.WebhookIntegration)
                .WithFab(Munich)
                .WithClock(Clock.UtcNow)
                .Build(),
            version: 3);
        await keycloak.CreateClientAsync(
            RuntimeKeycloakClient.ForWebhook(clientId, "qa", Munich), "/fabs/munich", CancellationToken.None);
    }
}
