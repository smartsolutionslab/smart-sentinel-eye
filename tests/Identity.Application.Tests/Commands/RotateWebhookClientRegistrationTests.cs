using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using SmartSentinelEye.Identity.Application.Commands;
using SmartSentinelEye.Identity.Application.Commands.Handlers;
using SmartSentinelEye.Identity.Application.DTOs;
using SmartSentinelEye.Identity.Application.Tests.Fakes;
using SmartSentinelEye.Identity.Domain.RegisteredClient;
using SmartSentinelEye.Shared.Kernel;
using RegisteredClientAggregate = SmartSentinelEye.Identity.Domain.RegisteredClient.RegisteredClient;

namespace SmartSentinelEye.Identity.Application.Tests.Commands;

/// <summary>A revoked name can be registered again, so a client belongs to one registration and not to the name.</summary>
public class RotateWebhookClientRegistrationTests
{
    private static readonly FakeClock Clock =
        new(DateTimeOffset.Parse("2026-05-29T08:00:00Z", CultureInfo.InvariantCulture));

    private static readonly FabIdentifier Munich = FabIdentifier.From("munich");

    private static readonly WebhookIntegrationIdentifier First = WebhookIntegrationIdentifier.From(Guid.CreateVersion7());

    private static readonly WebhookIntegrationIdentifier Second = WebhookIntegrationIdentifier.From(Guid.CreateVersion7());

    private readonly InMemoryRegisteredClientRepository clients = new();
    private readonly FakeKeycloakAdminClient keycloak = new();
    private readonly FakeWebhookIntegrationStatusLookup status = new();
    private readonly FakeEventBus bus = new();

    [Fact]
    public async Task A_new_client_belongs_to_the_live_registration()
    {
        NameIsHeldBy(First);

        (await CreateAsync()).IsSuccess.ShouldBeTrue();

        ActiveClient().WebhookIntegration.ShouldBe(First);
    }

    [Fact]
    public async Task An_unassigned_client_is_assigned_when_its_name_was_registered_only_once()
    {
        var client = await GivenAnUnassignedClientAsync();
        NameIsHeldBy(First);

        (await RotateAsync(client)).IsSuccess.ShouldBeTrue();

        ActiveClient().WebhookIntegration.ShouldBe(First);
    }

    [Fact]
    public async Task An_unassigned_client_stays_unassigned_when_it_may_belong_to_an_earlier_registration()
    {
        var client = await GivenAnUnassignedClientAsync();
        NameIsHeldBy(Second, released: true);

        (await RotateAsync(client)).IsSuccess.ShouldBeTrue();

        ActiveClient().WebhookIntegration.ShouldBeNull();
    }

    private void NameIsHeldBy(WebhookIntegrationIdentifier registration, bool released = false)
    {
        status.Live = Option<WebhookIntegrationIdentifier>.Some(registration);
        status.NameWasReleased = released;
    }

    private async Task<RegisteredClientAggregate> GivenAnUnassignedClientAsync()
    {
        status.Live = Option<WebhookIntegrationIdentifier>.None;
        (await CreateAsync()).IsSuccess.ShouldBeTrue();
        return ActiveClient();
    }

    private RegisteredClientAggregate ActiveClient() =>
        clients.Clients.Where(client => client.DisabledAt is null).ShouldHaveSingleItem();

    private Task<Result<WebhookClientCredentialsDto, RotateWebhookClientError>> CreateAsync() =>
        HandleAsync(Option<int>.None);

    private Task<Result<WebhookClientCredentialsDto, RotateWebhookClientError>> RotateAsync(
        RegisteredClientAggregate client) =>
        HandleAsync(Option<int>.Some(client.Version.Value));

    private Task<Result<WebhookClientCredentialsDto, RotateWebhookClientError>> HandleAsync(Option<int> expectedVersion)
    {
        RotateWebhookClientCommandHandler handler = new(
            clients,
            keycloak,
            status,
            bus,
            new NoOpTransactionalCommit(),
            Clock,
            Disabling(),
            TimeProvider.System,
            NullLogger<RotateWebhookClientCommandHandler>.Instance);
        RotateWebhookClientCommand command =
            new("qa", Munich, OperatorIdentifier.From(Guid.CreateVersion7()), expectedVersion);
        return handler.HandleAsync(command, CancellationToken.None);
    }

    private DisableWebhookClientCommandHandler Disabling() =>
        new(clients, keycloak, Clock, NullLogger<DisableWebhookClientCommandHandler>.Instance);
}
