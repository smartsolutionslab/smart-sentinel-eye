using Microsoft.AspNetCore.Mvc;
using SmartSentinelEye.Identity.Application.DTOs;
using SmartSentinelEye.Identity.Application.Queries;
using SmartSentinelEye.Identity.Application.Queries.Handlers;
using SmartSentinelEye.ServiceDefaults;
using SmartSentinelEye.ServiceDefaults.Authorization;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Identity.Api;

/// <summary>
/// Puts a name to the actor of an audit row, which keeps the identifier only. Not bounded to the
/// caller's fabs: somebody who acted in one may belong to another, or to none any more.
/// </summary>
public static class UsersEndpoints
{
    // Keeps the request line well under the 8 KB a server accepts; an audit page needs 50.
    private const int MaximumIdentifiers = 100;

    private const int MaximumUsernameLength = 255;

    public static IEndpointRouteBuilder MapUsersEndpoints(this IEndpointRouteBuilder app)
    {
        Ensure.That(app).IsNotNull();

        var group = app.MapGroup("/users")
            .RequireAuthorization(Scope.Sse.Audit.Read)
            .WithTags("IdentityUsers");

        group.MapGet("/", Find)
            .WithName("FindUser")
            .WithSummary("Find the user with exactly this username; an empty list when there is none. Required scope: sse.audit.read")
            .Produces<IReadOnlyList<UsernameDto>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status502BadGateway);

        group.MapGet("/names", GetNames)
            .WithName("GetUsernames")
            .WithSummary("The usernames behind up to 100 user identifiers; unknown ones are left out. Required scope: sse.audit.read")
            .Produces<IReadOnlyList<UsernameDto>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status502BadGateway);

        return app;
    }

    private static async Task<IResult> Find(
        [FromServices] FindUserQueryHandler handler,
        CancellationToken cancellationToken,
        [FromQuery] string username = "")
    {
        if (string.IsNullOrWhiteSpace(username) || username.Length > MaximumUsernameLength)
        {
            return InvalidInput($"Name a username of at most {MaximumUsernameLength} characters.");
        }

        var result = await handler.HandleAsync(new FindUserQuery(username), cancellationToken);

        return result.Match<IResult>(onSuccess: Results.Ok, onFailure: error => error.ToProblem());
    }

    private static async Task<IResult> GetNames(
        [FromQuery(Name = "identifier")] Guid[] identifiers,
        [FromServices] GetUsernamesQueryHandler handler,
        CancellationToken cancellationToken)
    {
        if (identifiers.Length is 0 or > MaximumIdentifiers)
        {
            return InvalidInput($"Name between 1 and {MaximumIdentifiers} identifiers.");
        }

        var result = await handler.HandleAsync(new GetUsernamesQuery(identifiers), cancellationToken);

        return result.Match<IResult>(onSuccess: Results.Ok, onFailure: error => error.ToProblem());
    }

    private static IResult InvalidInput(string detail) =>
        Results.Problem(title: "USER_INVALID_INPUT", detail: detail, statusCode: StatusCodes.Status400BadRequest);
}
