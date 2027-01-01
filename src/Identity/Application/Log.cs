using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Logging;
using SmartSentinelEye.Identity.Domain.RegisteredClient;

namespace SmartSentinelEye.Identity.Application;

[ExcludeFromCodeCoverage]
internal static partial class Log
{
    // Spec 052. Reported at Information because "how many kiosk accounts held a
    // privilege they should not, and lost it" is the sort of thing worth being
    // able to read back after the fact. Spec 132 (#2169) left the text and the
    // field names alone and corrected what StrippedCount counts: accounts that
    // changed, not accounts reached. The caller stays silent at zero.
    [LoggerMessage(Level = LogLevel.Information, Message = "Stripped inherited realm privileges from {StrippedCount} of {KioskCount} enrolled kiosk accounts.")]
    public static partial void SweptKioskPrivileges(this ILogger logger, int strippedCount, int kioskCount);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not strip inherited realm privileges from kiosk '{ClientId}'; it still holds them.")]
    public static partial void CouldNotSweepKiosk(this ILogger logger, string clientId, Exception exception);

    // Spec 320 (#2181). Warning, not Information: disabling a live credential
    // is security-relevant and must stand out from the summary line below.
    [LoggerMessage(Level = LogLevel.Warning, Message = "Disabled orphaned Keycloak client '{ClientId}' (kind {Kind}), whose service account is {Age} old with no active registered-client row.")]
    public static partial void DisabledOrphanedClient(this ILogger logger, string clientId, string kind, TimeSpan age);

    // Silent at zero, as spec 132 made KioskPrivilegeSweep's own summary.
    [LoggerMessage(Level = LogLevel.Information, Message = "Orphan sweep disabled {Disabled} of {Examined} enabled, stamped device/kiosk clients with no active registered-client row.")]
    public static partial void SweptOrphanedClients(this ILogger logger, int disabled, int examined);

    // Error: the mass-disable guard (spec 320 §4.3) tripping means a restored
    // or wrong database, not a rare cancellation, and nothing was disabled.
    [LoggerMessage(Level = LogLevel.Error, Message = "Refused to disable {Candidates} of {Examined} enabled, stamped device/kiosk clients — more than half the fleet looks orphaned, which is more likely the wrong database than a rare cancellation. Nothing was disabled.")]
    public static partial void OrphanedClientSweepRefused(this ILogger logger, int candidates, int examined);

    // Shared by the age read, the disable call, and a stamped clientId
    // ClientId.From rejects — each leaves the client untouched and reported
    // rather than guessed at. exception is null only for "no service account
    // user at all", which is not itself an exception.
    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not reconcile stamped Keycloak client '{ClientId}' during the orphan sweep; it was left untouched.")]
    public static partial void CouldNotSweepOrphanedClient(this ILogger logger, string clientId, Exception? exception);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Published DeviceRegisteredV1 for {ClientId}.")]
    public static partial void PublishedDeviceRegisteredV1(this ILogger logger, ClientId clientId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Published KioskEnrolledV1 for {ClientId}.")]
    public static partial void PublishedKioskEnrolledV1(this ILogger logger, ClientId clientId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Disabled device {Identifier} '{ClientId}'.")]
    public static partial void DisabledDevice(this ILogger logger, RegisteredClientIdentifier identifier, ClientId clientId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Disabled kiosk {Identifier} '{ClientId}'.")]
    public static partial void DisabledKiosk(this ILogger logger, RegisteredClientIdentifier identifier, ClientId clientId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Rotated webhook integration '{IntegrationName}' to clientId '{ClientId}'.")]
    public static partial void RotatedWebhookIntegration(this ILogger logger, string integrationName, ClientId clientId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Enrolled kiosk {Identifier} '{ClientId}' for fab {Fab}.")]
    public static partial void EnrolledKiosk(this ILogger logger, RegisteredClientIdentifier identifier, ClientId clientId, FabIdentifier fab);

    [LoggerMessage(Level = LogLevel.Information, Message = "Registered device {Identifier} '{ClientId}' ({DeviceType}/{DeviceIdentifier}) for fab {Fab}.")]
    public static partial void RegisteredDevice(this ILogger logger, RegisteredClientIdentifier identifier, ClientId clientId, string deviceType, string deviceIdentifier, FabIdentifier fab);

    [LoggerMessage(Level = LogLevel.Information, Message = "Disabled webhook client {Identifier} '{ClientId}'.")]
    public static partial void DisabledWebhookClient(this ILogger logger, RegisteredClientIdentifier identifier, ClientId clientId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Ignoring WebhookIntegrationRevokedV1 with invalid name '{Name}'.")]
    public static partial void InvalidRevocationName(this ILogger logger, Exception exception, string name);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Webhook integration '{Name}' revocation event carried an unusable fab '{Fab}' and was ignored.")]
    public static partial void RevocationFabInvalid(this ILogger logger, Exception? exception, string name, string fab);

    [LoggerMessage(Level = LogLevel.Information, Message = "No webhook client to disable for revoked integration '{Name}' in fab {Fab}.")]
    public static partial void NoWebhookClientToDisable(this ILogger logger, string name, FabIdentifier fab);

    [LoggerMessage(Level = LogLevel.Information, Message = "Revocation of integration '{Name}' in fab {Fab} left the webhook client enabled: it belongs to another registration of the name.")]
    public static partial void RevocationOfAnotherRegistration(this ILogger logger, string name, FabIdentifier fab);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Webhook client disable failed for integration '{Name}': {Code} {Message}.")]
    public static partial void WebhookClientDisableFailed(this ILogger logger, string name, string code, string message);

    // The race-path retry (WebhookClientRaceDisableFailed, #2789) shares the
    // disable step with the revocation handler but not its messages: an
    // operator searching for a revocation must not find a different cause.
    [LoggerMessage(Level = LogLevel.Warning, Message = "Ignoring WebhookClientRaceDisableFailed retry for integration '{Name}' in fab {Fab}: the name cannot form a valid client id.")]
    public static partial void RaceDisableInvalidIntegrationName(this ILogger logger, Exception exception, string name, FabIdentifier fab);

    [LoggerMessage(Level = LogLevel.Warning, Message = "WebhookClientRaceDisableFailed retry for integration '{Name}' carried an unusable fab '{Fab}' and was ignored.")]
    public static partial void RaceDisableFabInvalid(this ILogger logger, Exception? exception, string name, string fab);

    [LoggerMessage(Level = LogLevel.Information, Message = "WebhookClientRaceDisableFailed retry found no webhook client to disable for integration '{Name}' in fab {Fab}; it is already disabled.")]
    public static partial void RaceDisableNothingToDisable(this ILogger logger, string name, FabIdentifier fab);

    [LoggerMessage(Level = LogLevel.Information, Message = "WebhookClientRaceDisableFailed retry for integration '{Name}' in fab {Fab} left the webhook client enabled: it belongs to another registration of the name.")]
    public static partial void RaceDisableOfAnotherRegistration(this ILogger logger, string name, FabIdentifier fab);

    [LoggerMessage(Level = LogLevel.Warning, Message = "WebhookClientRaceDisableFailed retry could not disable the webhook client for integration '{Name}' in fab {Fab}: {Code} {Message}.")]
    public static partial void RaceDisableFailed(this ILogger logger, string name, FabIdentifier fab, string code, string message);

    // Information, not Warning: a caller rotating a revoked integration is
    // an expected refusal, not something broken.
    [LoggerMessage(Level = LogLevel.Information, Message = "Refused rotation of revoked webhook integration '{IntegrationName}' in fab {Fab}.")]
    public static partial void RefusedRotationOfRevokedIntegration(this ILogger logger, string integrationName, FabIdentifier fab);

    // The Infrastructure adapter logs its own Warning naming the reason, so
    // this one needs no detail.
    [LoggerMessage(Level = LogLevel.Warning, Message = "Refused rotation of webhook integration '{IntegrationName}' in fab {Fab}: its revocation status could not be confirmed.")]
    public static partial void RefusedRotationStatusUnavailable(this ILogger logger, string integrationName, FabIdentifier fab);

    // The create-branch TOCTOU re-check: the row committed before a racing
    // revoke or an unconfirmable status was seen, so the just-created client
    // is disabled in place of the async disable that found no row yet.
    [LoggerMessage(Level = LogLevel.Information, Message = "Disabled webhook client '{ClientId}' for integration '{IntegrationName}' immediately after creating it: its revocation status changed while it was being created.")]
    public static partial void DisabledClientCreatedDuringRevokeRace(this ILogger logger, string integrationName, ClientId clientId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Webhook client '{ClientId}' for integration '{IntegrationName}' was created while a revoke was landing, and could not be disabled afterwards. It may still be enabled; a durable retry is being published with the rotation's commit.")]
    public static partial void CouldNotDisableClientCreatedDuringRevokeRace(this ILogger logger, Exception exception, string integrationName, ClientId clientId);

    // The race-path disable's own save losing Layer-2 to the asynchronous
    // WebhookIntegrationRevokedV1 handler's DisableWebhookClientCommand: both
    // call the same handler, and whichever's save commits first wins. The
    // same is true when that handler's own fab-scoped lookup finds the row
    // already gone (its Disabled filter excludes it) rather than hitting a
    // save conflict directly. Either way the client is disabled, so this
    // records which path got there first rather than reporting a failure.
    [LoggerMessage(Level = LogLevel.Information, Message = "Webhook client '{ClientId}' for integration '{IntegrationName}' was already disabled by the asynchronous WebhookIntegrationRevokedV1 handler before this create-branch race check's own disable could land.")]
    public static partial void AlreadyDisabledConcurrentlyDuringRevokeRace(this ILogger logger, string integrationName, ClientId clientId);

    // The rotate-branch counterparts: the client already existed, so none of
    // these may claim it was created.
    [LoggerMessage(Level = LogLevel.Information, Message = "Disabled webhook client '{ClientId}' for integration '{IntegrationName}' immediately after rotating its secret: its revocation status changed while it was being rotated.")]
    public static partial void DisabledClientRotatedDuringRevokeRace(this ILogger logger, string integrationName, ClientId clientId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Webhook client '{ClientId}' for integration '{IntegrationName}' was rotated while a revoke was landing, and could not be disabled afterwards. It may still be enabled; a durable retry is being published with the rotation's commit.")]
    public static partial void CouldNotDisableClientRotatedDuringRevokeRace(this ILogger logger, Exception exception, string integrationName, ClientId clientId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Webhook client '{ClientId}' for integration '{IntegrationName}' was already disabled by the asynchronous WebhookIntegrationRevokedV1 handler before this rotate-branch race check's own disable could land.")]
    public static partial void AlreadyDisabledConcurrentlyDuringRotateRevokeRace(this ILogger logger, string integrationName, ClientId clientId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Revocation status of integration '{IntegrationName}' could not be confirmed after rotating webhook client '{ClientId}'; the client was left enabled and the rotation is announced.")]
    public static partial void RotationRecheckStatusUnverifiable(this ILogger logger, string integrationName, ClientId clientId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Webhook client '{ClientId}' for integration '{IntegrationName}' was revoked while its secret was being rotated, and the disable could not be repeated afterwards. It may still be enabled in Keycloak; check it there. The orphaned-client sweep normally disables it within about an hour.")]
    public static partial void CouldNotRepeatDisableAfterSecretRoll(this ILogger logger, Exception exception, string integrationName, ClientId clientId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Keycloak call failed while {Operation} '{ClientId}'.")]
    public static partial void KeycloakCallFailed(this ILogger logger, Exception exception, string operation, ClientId clientId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not read usernames from Keycloak.")]
    public static partial void UsernameLookupFailed(this ILogger logger, Exception exception);
}
