using Microsoft.Extensions.Logging;
using SmartSentinelEye.Identity.Application.DTOs;
using SmartSentinelEye.Identity.Application.KeycloakAdmin;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Identity.Application.Queries.Handlers;

public sealed class FindUserQueryHandler(IUsernameLookup usernames, ILogger<FindUserQueryHandler> logger)
    : IQueryHandler<FindUserQuery, Result<IReadOnlyList<UsernameDto>, UsernameLookupError>>
{
    public async Task<Result<IReadOnlyList<UsernameDto>, UsernameLookupError>> HandleAsync(
        FindUserQuery query,
        CancellationToken cancellationToken)
    {
        Ensure.That(query).IsNotNull();

        try
        {
            var found = await usernames.FindByUsernameAsync(query.Username, cancellationToken);
            IReadOnlyList<UsernameDto> users = found.HasValue ? [found.Value] : [];
            return Success(users);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.UsernameLookupFailed(exception);
            return Failure(UsernameLookupFailures.KeycloakUnavailable());
        }
    }
}
