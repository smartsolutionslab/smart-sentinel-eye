using Microsoft.Extensions.Logging;
using SmartSentinelEye.Identity.Application.DTOs;
using SmartSentinelEye.Identity.Application.KeycloakAdmin;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Identity.Application.Queries.Handlers;

public sealed class GetUsernamesQueryHandler(IUsernameLookup usernames, ILogger<GetUsernamesQueryHandler> logger)
    : IQueryHandler<GetUsernamesQuery, Result<IReadOnlyList<UsernameDto>, UsernameLookupError>>
{
    public async Task<Result<IReadOnlyList<UsernameDto>, UsernameLookupError>> HandleAsync(
        GetUsernamesQuery query,
        CancellationToken cancellationToken)
    {
        Ensure.That(query).IsNotNull();

        try
        {
            return Success(await usernames.GetUsernamesAsync(query.Identifiers, cancellationToken));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.UsernameLookupFailed(exception);
            return Failure(UsernameLookupFailures.KeycloakUnavailable());
        }
    }
}
