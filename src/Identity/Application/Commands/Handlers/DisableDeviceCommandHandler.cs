using Microsoft.Extensions.Logging;
using SmartSentinelEye.Identity.Application.KeycloakAdmin;
using SmartSentinelEye.Identity.Domain.RegisteredClient;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Identity.Application.Commands.Handlers;

public sealed class DisableDeviceCommandHandler(
    IRegisteredClientRepository clients,
    IKeycloakAdminClient keycloak,
    IClock clock,
    ILogger<DisableDeviceCommandHandler> logger)
    : ICommandHandler<DisableDeviceCommand, Result<RegisteredClientIdentifier, DisableDeviceError>>
{
    public async Task<Result<RegisteredClientIdentifier, DisableDeviceError>> HandleAsync(
        DisableDeviceCommand command, CancellationToken cancellationToken)
    {
        Ensure.That(command).IsNotNull();
        (var clientId, var fab) = command;

        var found = await clients
            .GetWithinFabAsync(fab, clientId, cancellationToken);
        if (!found.HasValue || found.Value.Kind != ClientKind.Device)
        {
            return Failure(DisableDeviceFailures.DeviceNotFound(clientId.Value));
        }

        // Not the request token from here on: Keycloak and our record must not end up disagreeing when the caller leaves.
        try
        {
            await keycloak.DisableClientAsync(clientId.Value, CancellationToken.None);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.KeycloakCallFailed(ex, "disabling a device", clientId);
            return Failure(DisableDeviceFailures.KeycloakUnavailable(ex.GetType().Name));
        }

        var client = found.Value;
        client.Disable(clock);
        await clients.SaveAsync(CancellationToken.None);

        logger.DisabledDevice(client.Id, clientId);

        return Success(client.Id);
    }
}
