using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SmartSentinelEye.Identity.Application.Commands;
using SmartSentinelEye.Identity.Application.Commands.Handlers;
using SmartSentinelEye.Identity.Application.DTOs;
using SmartSentinelEye.Identity.Application.EventHandlers;
using SmartSentinelEye.Identity.Application.KeycloakAdmin;
using SmartSentinelEye.Identity.Application.Tests.Fakes;
using SmartSentinelEye.Identity.Application.WebhookIntegrations;
using SmartSentinelEye.Identity.Domain.RegisteredClient;
using SmartSentinelEye.Identity.Domain.Tests.RegisteredClient;
using SmartSentinelEye.Shared.Contracts.Identity;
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
    public async Task The_announcement_names_the_registration_that_was_rotated()
    {
        NameIsHeldBy(First);

        (await CreateAsync()).IsSuccess.ShouldBeTrue();

        bus.Published.OfType<WebhookIntegrationRotatedV1>().ShouldHaveSingleItem().Integration.ShouldBe(First.Value);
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

    [Fact]
    public async Task A_client_left_over_from_an_earlier_registration_is_ended_and_a_new_one_is_created()
    {
        var leftover = await GivenTheClientOfAsync(First);
        NameIsHeldBy(Second, released: true);

        var result = await CreateAsync();

        result.IsSuccess.ShouldBeTrue();
        leftover.DisabledAt.ShouldNotBeNull();
        keycloak.Disabled.ShouldBe(["webhook-qa"]);
        keycloak.Created.Count.ShouldBe(2);
        ActiveClient().Id.ShouldNotBe(leftover.Id);
        ActiveClient().WebhookIntegration.ShouldBe(Second);
        keycloak.Enabled.ShouldContain("webhook-qa");
    }

    [Fact]
    public async Task A_client_left_over_from_an_earlier_registration_is_not_rotated_with_its_version()
    {
        var leftover = await GivenTheClientOfAsync(First);
        NameIsHeldBy(Second, released: true);

        var result = await RotateAsync(leftover);

        result.Error.ShouldBe(RotateWebhookClientFailures.WebhookClientNotFound("webhook-qa", leftover.Version.Value));
        leftover.LastRotatedAt.ShouldBeNull();
        keycloak.Disabled.ShouldBeEmpty();
    }

    [Fact]
    public async Task Nothing_is_created_while_Keycloak_cannot_end_the_client_left_over()
    {
        var leftover = await GivenTheClientOfAsync(First);
        NameIsHeldBy(Second, released: true);
        keycloak.FailNextDisableWith = new HttpRequestException("connection refused");

        var result = await CreateAsync();

        result.Error.Code.ShouldBe("KEYCLOAK_UNAVAILABLE");
        leftover.DisabledAt.ShouldBeNull();
        keycloak.Created.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_late_revocation_that_ends_the_client_left_over_first_is_a_conflict()
    {
        await GivenTheClientOfAsync(First);
        NameIsHeldBy(Second, released: true);
        clients.FailNextSaveWith = new DbUpdateConcurrencyException("the revocation saved first");

        await Should.ThrowAsync<DbUpdateConcurrencyException>(CreateAsync);

        keycloak.Created.Count.ShouldBe(1);
    }

    [Fact]
    public async Task An_unassigned_client_is_not_taken_for_one_left_over()
    {
        var client = await GivenAnUnassignedClientAsync();
        NameIsHeldBy(Second, released: true);

        var result = await CreateAsync();

        result.Error.ShouldBe(
            RotateWebhookClientFailures.WebhookClientAlreadyExists("webhook-qa", client.Version.Value));
        keycloak.Disabled.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_client_of_a_later_registration_is_not_taken_for_one_left_over()
    {
        var later = await GivenTheClientOfAsync(Second);
        NameIsHeldBy(First);
        TheNameMovesOnDuringTheRotation();

        var result = await CreateAsync();

        result.Error.ShouldBe(RotateWebhookClientFailures.WebhookIntegrationRevoked("qa"));
        later.DisabledAt.ShouldBeNull();
        keycloak.Disabled.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_new_client_is_disabled_when_the_name_is_registered_again_during_the_rotation()
    {
        NameIsHeldBy(First);
        TheNameMovesOnDuringTheRotation();

        (await CreateAsync()).IsSuccess.ShouldBeTrue();

        clients.Clients.ShouldHaveSingleItem().DisabledAt.ShouldNotBeNull();
        keycloak.Enabled.ShouldBeEmpty();
        bus.Published.OfType<WebhookIntegrationRotatedV1>().ShouldBeEmpty();
    }

    [Fact]
    public async Task An_existing_client_is_disabled_when_the_name_is_registered_again_during_the_rotation()
    {
        var client = await GivenTheClientOfAsync(First);
        TheNameMovesOnDuringTheRotation();

        (await RotateAsync(client)).IsSuccess.ShouldBeTrue();

        client.DisabledAt.ShouldNotBeNull();
        keycloak.Enabled.ShouldBeEmpty();
        bus.Published.OfType<WebhookIntegrationRotatedV1>().Count().ShouldBe(1, "only the client's creation was announced");
    }

    [Fact]
    public async Task The_retry_of_a_failed_disable_names_the_registration()
    {
        NameIsHeldBy(First);
        status.EnqueueStatuses(WebhookIntegrationStatus.Active, WebhookIntegrationStatus.Revoked);
        keycloak.FailNextDisableWith = new HttpRequestException("connection refused");

        (await CreateAsync()).IsSuccess.ShouldBeTrue();

        bus.Published.OfType<WebhookClientRaceDisableFailed>().ShouldHaveSingleItem()
            .Integration.ShouldBe(First.Value);
    }

    [Fact]
    public async Task A_rotation_that_is_overtaken_leaves_the_client_of_the_next_registration_enabled()
    {
        var overtaken = await GivenTheClientOfAsync(First);
        status.Calls.Clear();
        status.BeforeAnswer = call =>
        {
            if (call == 2)
            {
                overtaken.Disable(Clock);
                clients.Seed(ClientOf(Second));
                NameIsHeldBy(Second, released: true);
            }
        };

        (await RotateAsync(overtaken)).IsSuccess.ShouldBeTrue();

        ActiveClient().WebhookIntegration.ShouldBe(Second);
        keycloak.Disabled.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_revocation_overtaken_on_its_way_to_Keycloak_leaves_the_next_client_enabled()
    {
        var leftover = await GivenTheClientOfAsync(First);
        keycloak.BeforeDisable = async () =>
        {
            NameIsHeldBy(Second, released: true);
            (await CreateAsync()).IsSuccess.ShouldBeTrue();
        };

        await Disabling().HandleAsync(
            new DisableWebhookClientCommand(leftover.ClientId, Munich, Option<WebhookIntegrationIdentifier>.Some(First)),
            CancellationToken.None);

        ActiveClient().WebhookIntegration.ShouldBe(Second);
        keycloak.Enabled.ShouldContain("webhook-qa");
    }

    [Fact]
    public async Task A_rotation_that_is_overtaken_leaves_the_next_client_enabled_before_its_row_exists()
    {
        var overtaken = await GivenTheClientOfAsync(First);
        status.Calls.Clear();
        status.BeforeAnswer = call =>
        {
            if (call == 2)
            {
                overtaken.Disable(Clock);
                keycloak.Enabled.Clear();
                NameIsHeldBy(Second, released: true);
                keycloak.CreateClientAsync(
                    RuntimeKeycloakClient.ForWebhook(
                        overtaken.ClientId, "qa", Munich, Option<WebhookIntegrationIdentifier>.Some(Second)),
                    "/fabs/munich",
                    CancellationToken.None);
            }
        };

        (await RotateAsync(overtaken)).IsSuccess.ShouldBeTrue();

        keycloak.Enabled.ShouldContain("webhook-qa");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_version_of_an_ended_client_does_not_rotate_the_next_one(bool revocationIsLate)
    {
        var ended = await GivenTheClientOfAsync(First);
        var held = ended.Version.Value;
        if (!revocationIsLate)
        {
            await Disabling().HandleAsync(
                new DisableWebhookClientCommand(ended.ClientId, Munich), CancellationToken.None);
        }

        NameIsHeldBy(Second, released: true);
        (await CreateAsync()).IsSuccess.ShouldBeTrue();

        var result = await HandleAsync(Option<int>.Some(held));

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe("WEBHOOK_CLIENT_STALE");
        ActiveClient().LastRotatedAt.ShouldBeNull();
    }

    [Fact]
    public async Task A_rotation_overtaken_on_its_way_to_Keycloak_leaves_the_next_secret_alone()
    {
        var overtaken = await GivenTheClientOfAsync(First);
        var nextSecret = string.Empty;
        keycloak.BeforeSecretRoll = async () =>
        {
            NameIsHeldBy(Second, released: true);
            nextSecret = (await CreateAsync()).Value.ClientSecret;
        };

        var result = await RotateAsync(overtaken);

        result.IsFailure.ShouldBeTrue();
        nextSecret.ShouldNotBeEmpty();
        keycloak.CurrentSecrets["webhook-qa"].ShouldBe(nextSecret);
    }

    private static RegisteredClientAggregate ClientOf(WebhookIntegrationIdentifier registration)
    {
        var client = new RegisteredClientBuilder()
            .WithClientId("webhook-qa")
            .WithKind(ClientKind.WebhookIntegration)
            .WithFab(Munich)
            .WithClock(Clock.UtcNow)
            .Build();
        client.AssignTo(registration);
        return client;
    }

    private void TheNameMovesOnDuringTheRotation()
    {
        status.Calls.Clear();
        status.BeforeAnswer = call =>
        {
            if (call > 1)
            {
                NameIsHeldBy(Second, released: true);
            }
        };
    }

    private async Task<RegisteredClientAggregate> GivenTheClientOfAsync(WebhookIntegrationIdentifier registration)
    {
        NameIsHeldBy(registration);
        (await CreateAsync()).IsSuccess.ShouldBeTrue();
        return ActiveClient();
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
