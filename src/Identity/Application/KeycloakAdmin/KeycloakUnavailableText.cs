namespace SmartSentinelEye.Identity.Application.KeycloakAdmin;

internal static class KeycloakUnavailableText
{
    // Fixed on purpose: the exception text stays in the log, not in the response.
    public const string Message = "Keycloak could not be reached or refused the request. Try again later.";
}
