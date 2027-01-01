using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using SmartSentinelEye.EventIngestion.Application.EventHandlers;
using SmartSentinelEye.EventIngestion.Application.Tests.Fakes;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.EventIngestion.Domain.Tests.WebhookIntegration;
using SmartSentinelEye.EventIngestion.Domain.WebhookIntegration;
using SmartSentinelEye.EventIngestion.Domain.WebhookIntegration.Events;
using SmartSentinelEye.Shared.Contracts.EventIngestion;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.EventIngestion.Application.Tests.EventHandlers;

/// <summary>
/// Spec 264 (#2206). Mirrors <see cref="EventIngestedDomainEventHandlerTests"/>'
/// shape: the handler's whole job is to translate the in-process domain event
/// into the V1 on the bus (plan.md §5.1). Red: compile, until
/// <c>WebhookIntegrationRevokedDomainEventHandler</c> and the domain event's
/// <c>Fab</c> field exist.
/// </summary>
public class WebhookIntegrationRevokedDomainEventHandlerTests
{
    private static readonly DateTimeOffset RevokedAtMoment =
        DateTimeOffset.Parse("2026-05-28T08:14:33Z", CultureInfo.InvariantCulture);

    [Fact]
    public async Task Publishes_exactly_one_WebhookIntegrationRevokedV1_with_the_domain_events_fields()
    {
        FakeEventBus bus = new();
        WebhookIntegrationRevokedDomainEventHandler handler = new(
            bus, NullLogger<WebhookIntegrationRevokedDomainEventHandler>.Instance);

        var name = WebhookIntegrationName.From("w");
        var fab = FabIdentifier.From("munich");
        var revokedBy = OperatorIdentifier.From(Guid.CreateVersion7());
        WebhookIntegrationRevokedDomainEvent domainEvent = new(WebhookIntegrationIdentifier.New(), name, fab, RevokedAtMoment, revokedBy);

        await handler.Handle(domainEvent, CancellationToken.None);

        var v1 = bus.Published.OfType<WebhookIntegrationRevokedV1>().ShouldHaveSingleItem();
        v1.IntegrationName.ShouldBe("w");
        v1.RevokedAt.ShouldBe(RevokedAtMoment);
        v1.Metadata.Fab.ShouldBe("munich");
        v1.Metadata.OccurredAt.ShouldBe(RevokedAtMoment);
        v1.Metadata.Actor.ShouldBe(revokedBy.Value);
    }

    [Fact]
    public async Task The_revocation_names_the_registration_that_was_revoked()
    {
        FakeEventBus bus = new();
        WebhookIntegrationRevokedDomainEventHandler handler = new(
            bus, NullLogger<WebhookIntegrationRevokedDomainEventHandler>.Instance);
        FakeClock clock = new(RevokedAtMoment);
        var integration = new WebhookIntegrationBuilder()
            .WithName("w")
            .WithFab("munich")
            .WithDefaultKind("WebhookAlarm")
            .At(clock.UtcNow)
            .Build();
        integration.Revoke(clock, OperatorIdentifier.From(Guid.CreateVersion7()));

        await handler.Handle(
            integration.PendingEvents.OfType<WebhookIntegrationRevokedDomainEvent>().ShouldHaveSingleItem(),
            CancellationToken.None);

        bus.Published.OfType<WebhookIntegrationRevokedV1>().ShouldHaveSingleItem()
            .Integration.ShouldBe(integration.Id.Value);
    }
}
