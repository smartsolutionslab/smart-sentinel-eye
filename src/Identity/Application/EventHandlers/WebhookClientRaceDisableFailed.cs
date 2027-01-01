namespace SmartSentinelEye.Identity.Application.EventHandlers;

/// <param name="Integration">
/// Which registration of the name the client belongs to. Empty when the rotation did not know, and on a message from
/// before the field existed.
/// </param>
public sealed record WebhookClientRaceDisableFailed(string IntegrationName, string Fab, Guid? Integration = null);
