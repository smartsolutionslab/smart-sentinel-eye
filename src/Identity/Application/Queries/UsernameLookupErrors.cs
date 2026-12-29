using System.Net;
using SmartSentinelEye.Identity.Application.KeycloakAdmin;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Identity.Application.Queries;

public abstract record UsernameLookupError(string Code, string Message, HttpStatusCode Status)
    : ApiError(Code, Message, Status)
{
    public sealed record KeycloakUnavailable()
        : UsernameLookupError(
            "KEYCLOAK_UNAVAILABLE",
            KeycloakUnavailableText.Message,
            HttpStatusCode.BadGateway);
}

/// <summary>Builds the error as its base, which a handler's Result needs (ADR-0047).</summary>
public static class UsernameLookupFailures
{
    public static UsernameLookupError KeycloakUnavailable() => new UsernameLookupError.KeycloakUnavailable();
}
