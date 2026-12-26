using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using SmartSentinelEye.SystemVariables.Infrastructure;

namespace SmartSentinelEye.Architecture.Tests;

public class ReverseIndexSeederKeycloakAddressTests
{
    [Fact]
    public void SystemVariables_refuses_to_start_without_a_Keycloak_address()
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:rabbitmq"] = "amqp://guest:guest@127.0.0.1:5672",
            ["ConnectionStrings:system-variables-db"] =
                "Host=127.0.0.1;Database=unused;Username=unused;Password=unused",
        });

        var compose = () => builder.AddSystemVariablesInfrastructure();

        compose.ShouldThrow<InvalidOperationException>().Message.ShouldContain("Keycloak base URL not found");
    }
}
