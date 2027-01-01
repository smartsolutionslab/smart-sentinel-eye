using System.Globalization;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.EventIngestion.Domain.Tests.Event.Fakes;
using SmartSentinelEye.EventIngestion.Domain.WebhookIntegration;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.EventIngestion.Domain.Tests.WebhookIntegration;

/// <summary>
/// Hand-written fluent builder for <see cref="Domain.WebhookIntegration.WebhookIntegration"/>
/// aggregates per ADR-0054. Sensible defaults so tests can override only the
/// fields they care about.
/// </summary>
public sealed class WebhookIntegrationBuilder
{
    private WebhookIntegrationName name = WebhookIntegrationName.From("qa");
    private FabIdentifier fab = FabIdentifier.From("munich");
    private Kind defaultKind = Kind.From("QaResult");
    private OperatorIdentifier registeredBy = OperatorIdentifier.From(Guid.CreateVersion7());
    private FakeClock clock = new(
        DateTimeOffset.Parse("2026-05-28T08:14:33Z", CultureInfo.InvariantCulture));

    public WebhookIntegrationBuilder WithName(string name) => WithName(WebhookIntegrationName.From(name));
    public WebhookIntegrationBuilder WithName(WebhookIntegrationName name) { this.name = name; return this; }
    public WebhookIntegrationBuilder WithFab(string fab) => WithFab(FabIdentifier.From(fab));
    public WebhookIntegrationBuilder WithFab(FabIdentifier fab) { this.fab = fab; return this; }
    public WebhookIntegrationBuilder WithDefaultKind(string kind) => WithDefaultKind(Kind.From(kind));
    public WebhookIntegrationBuilder WithDefaultKind(Kind kind) { defaultKind = kind; return this; }
    public WebhookIntegrationBuilder RegisteredBy(OperatorIdentifier operatorIdentifier) { registeredBy = operatorIdentifier; return this; }
    public WebhookIntegrationBuilder At(DateTimeOffset moment) { clock = new FakeClock(moment); return this; }

    public Domain.WebhookIntegration.WebhookIntegration Build() => BuildWithToken().Integration;

    /// <summary>The integration with its plaintext token, which the aggregate hands out only once.</summary>
    public (Domain.WebhookIntegration.WebhookIntegration Integration, string PlainToken) BuildWithToken() =>
        Domain.WebhookIntegration.WebhookIntegration.Register(name, fab, defaultKind, registeredBy, clock);
}
