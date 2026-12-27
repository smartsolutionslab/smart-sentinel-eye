using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Http;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.ServiceDefaults.Authorization;

/// <summary>Names the missing scope in a 403 the framework would answer with an empty body.</summary>
public sealed class ScopeRefusalResultHandler : IAuthorizationMiddlewareResultHandler
{
    public const string ErrorCode = "SCOPE_NOT_GRANTED";

    private readonly AuthorizationMiddlewareResultHandler standard = new();

    public Task HandleAsync(
        RequestDelegate next,
        HttpContext context,
        AuthorizationPolicy policy,
        PolicyAuthorizationResult authorizeResult)
    {
        Ensure.That(context).IsNotNull();
        Ensure.That(authorizeResult).IsNotNull();

        var missing = authorizeResult.AuthorizationFailure?.FailedRequirements.OfType<ScopeRequirement>().FirstOrDefault();
        if (!authorizeResult.Forbidden || missing is null)
        {
            return standard.HandleAsync(next, context, policy, authorizeResult);
        }

        return Results.Problem(
            title: ErrorCode,
            detail: $"This action needs the scope '{missing.Scope}', which the caller was not granted.",
            statusCode: StatusCodes.Status403Forbidden).ExecuteAsync(context);
    }
}
