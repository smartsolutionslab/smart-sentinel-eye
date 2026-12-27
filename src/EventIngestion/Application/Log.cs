using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Logging;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.EventIngestion.Domain.RegisteredEventType;
using SmartSentinelEye.EventIngestion.Domain.SourceMode;
using SmartSentinelEye.EventIngestion.Domain.WebhookIntegration;

namespace SmartSentinelEye.EventIngestion.Application;

/// <summary>
/// Source-generated log methods for the EventIngestion application layer
/// (ADR-0050). <c>[LoggerMessage]</c> compiles each template into a
/// strongly-typed, allocation-free call that skips all work when the
/// level is disabled — this matters on the ingest hot path
/// (<see cref="EventHandlers.EventIngestedDomainEventHandler"/> fires per
/// ingested event), where the previous <c>logger.LogDebug(template, …)</c>
/// boxed the value-object arguments and parsed the template on every call.
/// </summary>
[ExcludeFromCodeCoverage] // source-generated logging glue, not business logic
internal static partial class Log
{
    [LoggerMessage(Level = LogLevel.Debug,
        Message = "Idempotent re-delivery of {Identifier} for fab {Fab}; no-op.")]
    public static partial void IdempotentReDelivery(this ILogger logger, EventIdentifier identifier, FabIdentifier fab);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Rejected {Identifier} ({Source}/{Device}) from a batch: {Code}. "
            + "It is acknowledged rather than retried — the rule that rejects it will reject it again.")]
    public static partial void BatchEnvelopeRejected(
        this ILogger logger, EventIdentifier identifier, Source source, DeviceIdentifier device, string code);

    [LoggerMessage(Level = LogLevel.Debug,
        Message = "Captured FabEventIngestedV1 for the outbox: {Identifier} ({Source}/{Device}). It is sent once the write commits.")]
    public static partial void CapturedIntegrationEvent(
        this ILogger logger, EventIdentifier identifier, Source source, DeviceIdentifier device);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Registered webhook integration '{Name}' ({Identifier}).")]
    public static partial void WebhookIntegrationRegistered(
        this ILogger logger, WebhookIntegrationName name, WebhookIntegrationIdentifier identifier);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Revoked webhook integration '{Name}' ({Identifier}).")]
    public static partial void WebhookIntegrationRevoked(
        this ILogger logger, WebhookIntegrationName name, WebhookIntegrationIdentifier identifier);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Published WebhookIntegrationRegisteredV1 for '{Name}' in fab {Fab}.")]
    public static partial void PublishedWebhookIntegrationRegisteredV1(
        this ILogger logger, WebhookIntegrationName name, FabIdentifier fab);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Published WebhookIntegrationRevokedV1 for '{Name}' in fab {Fab}.")]
    public static partial void PublishedWebhookIntegrationRevokedV1(
        this ILogger logger, WebhookIntegrationName name, FabIdentifier fab);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Ignoring WebhookIntegrationRotatedV1 with invalid name '{Name}'.")]
    public static partial void InvalidRotationName(this ILogger logger, Exception exception, string name);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Webhook integration '{Name}' not present; rotation event ignored.")]
    public static partial void RotationTargetMissing(this ILogger logger, string name);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Webhook integration '{Name}' in fab '{Fab}' was registered after this rotation; the rotation belongs to an earlier registration and was ignored.")]
    public static partial void RotationOlderThanRegistration(this ILogger logger, string name, string fab);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Webhook integration '{Name}' rotation event carried an unusable fab '{Fab}' and was ignored.")]
    public static partial void RotationFabInvalid(this ILogger logger, Exception? exception, string name, string fab);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Webhook integration '{Name}' rotation event named fab '{Fab}', which does not hold it; ignored.")]
    public static partial void RotationFabMismatch(this ILogger logger, string name, string fab);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Flipped webhook integration '{Name}' to JWT validation backed by Keycloak client '{ClientId}'.")]
    public static partial void WebhookIntegrationFlippedToJwt(this ILogger logger, string name, string clientId);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Registered event type '{Kind}' for fab {Fab} ({Identifier}).")]
    public static partial void EventTypeRegistered(
        this ILogger logger, FabIdentifier fab, Kind kind, RegisteredEventTypeIdentifier identifier);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Retired event type '{Kind}' for fab {Fab} ({Identifier}).")]
    public static partial void EventTypeRetired(
        this ILogger logger, FabIdentifier fab, Kind kind, RegisteredEventTypeIdentifier identifier);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Declared source mode '{Mode}' for {Source} in fab {Fab} ({Identifier}).")]
    public static partial void SourceModeDeclared(
        this ILogger logger, FabIdentifier fab, Source source, EventTypeMode mode, SourceModeIdentifier identifier);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Changed source mode to '{Mode}' for {Source} in fab {Fab} ({Identifier}).")]
    public static partial void SourceModeChanged(
        this ILogger logger, FabIdentifier fab, Source source, EventTypeMode mode, SourceModeIdentifier identifier);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Refused {Identifier} for fab {Fab}: event type '{Kind}' is not registered and source {Source} is strict.")]
    public static partial void UnregisteredEventTypeRefused(
        this ILogger logger, EventIdentifier identifier, FabIdentifier fab, Source source, Kind kind);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Held {Identifier} for fab {Fab}: event type '{Kind}' is not registered and source {Source} is discovery.")]
    public static partial void UnregisteredEventTypeHeld(
        this ILogger logger, EventIdentifier identifier, FabIdentifier fab, Source source, Kind kind);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Promoted {Count} held row(s) for event type '{Kind}' in fab {Fab}.")]
    public static partial void HeldRowsPromoted(this ILogger logger, FabIdentifier fab, Kind kind, int count);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Undeclared source mode for {Source} in fab {Fab} ({Identifier}).")]
    public static partial void SourceModeUndeclared(
        this ILogger logger, FabIdentifier fab, Source source, SourceModeIdentifier identifier);
}
