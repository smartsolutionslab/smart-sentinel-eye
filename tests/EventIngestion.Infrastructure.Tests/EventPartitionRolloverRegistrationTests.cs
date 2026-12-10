using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SmartSentinelEye.EventIngestion.Infrastructure.Persistence;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Tests;

public class EventPartitionRolloverRegistrationTests
{
    [Fact]
    public async Task The_composed_host_runs_the_partition_rollover_hosted_service()
    {
        var builder = Host.CreateEmptyApplicationBuilder(null);
        builder.Configuration.AddInMemoryCollection(Configuration);

        builder.AddEventIngestionInfrastructure();

        await using var provider = builder.Services.BuildServiceProvider();
        var hostedServices = provider.GetRequiredService<IEnumerable<IHostedService>>();

        hostedServices.ShouldContain(service => service is EventPartitionRolloverHostedService);
    }

    private static Dictionary<string, string?> Configuration =>
        new()
        {
            ["ConnectionStrings:event-ingestion-db"] = "Host=localhost;Database=x;Username=u;Password=p",
            ["ConnectionStrings:rabbitmq"] = "amqp://guest:guest@localhost:5672",
            ["ConnectionStrings:messaging"] = "amqp://guest:guest@localhost:5672",
            ["ConnectionStrings:keycloak"] = "http://localhost:8080",
            ["Mosquitto:Endpoint"] = "localhost:1883",
        };
}
