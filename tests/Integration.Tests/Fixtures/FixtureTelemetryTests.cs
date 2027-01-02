using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Microsoft.Extensions.Logging.Abstractions;

namespace SmartSentinelEye.Integration.Tests.Fixtures;

/// <summary>Builds the application model only; no resource is started.</summary>
[Trait("Category", "FixtureLogic")]
public class FixtureTelemetryTests
{
    private static readonly string[] Arguments =
    [
        "Parameters:PostgresUser=postgres",
        "Parameters:PostgresPassword=testpassword",
        "Parameters:KeycloakPassword=testkeycloak",
        "Parameters:RabbitMqPassword=testmessaging",
        "E2ETests=true",
    ];

    [Theory]
    [InlineData("event-ingestion")]
    [InlineData("system-variables")]
    [InlineData("audit-observability")]
    public async Task A_service_of_the_suite_is_given_no_telemetry_receiver(string service)
    {
        await using var builder =
            await DistributedApplicationTestingBuilder.CreateAsync<Projects.SmartSentinelEye_AppHost>(Arguments);
        var resource = builder.Resources.Single(candidate => candidate.Name == service);
        (await EnvironmentKeysAsync(builder, resource)).ShouldContain(
            FixtureTelemetry.ReceiverKey, "Aspire sets the address by itself, or there is nothing to leave off");

        FixtureTelemetry.LeaveOff(builder);

        (await EnvironmentKeysAsync(builder, resource)).ShouldNotContain(FixtureTelemetry.ReceiverKey);
    }

    private static async Task<IReadOnlyCollection<string>> EnvironmentKeysAsync(
        IDistributedApplicationTestingBuilder builder, IResource resource)
    {
        EnvironmentCallbackContext context = new(builder.ExecutionContext, resource)
        {
            Logger = NullLogger.Instance,
        };
        foreach (var annotation in resource.Annotations.OfType<EnvironmentCallbackAnnotation>().ToList())
        {
            await annotation.Callback(context);
        }

        return [.. context.EnvironmentVariables.Keys];
    }
}
