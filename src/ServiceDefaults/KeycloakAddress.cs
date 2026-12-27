using Microsoft.Extensions.Configuration;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.ServiceDefaults;

public static class KeycloakAddress
{
    // Aspire publishes Keycloak under one of three keys, depending on the dev-cert / HTTPS-upgrade configuration.
    public static string KeycloakBaseUrl(this IConfiguration configuration, string resourceName = "keycloak")
    {
        Ensure.That(configuration).IsNotNull();

        return configuration.GetConnectionString(resourceName)
            ?? configuration[$"services:{resourceName}:http:0"]
            ?? configuration[$"services:{resourceName}:https:0"]
            ?? throw new InvalidOperationException(
                $"Keycloak base URL not found. Looked for ConnectionStrings:{resourceName}, "
                + $"services:{resourceName}:http:0, services:{resourceName}:https:0.");
    }
}
