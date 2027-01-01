using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using SmartSentinelEye.AuditObservability.Infrastructure;

namespace SmartSentinelEye.Architecture.Tests;

/// <summary>
/// <c>/health</c> shows every registered check, and none may name or reach another system (ADR-0154 clause 2).
/// </summary>
public class AuditObservabilityHealthCheckRegistrationTests
{
    private static ServiceProvider Compose()
    {
        var builder = Host.CreateEmptyApplicationBuilder(null);

        // Nothing here is dialled: AddAuditObservabilityInfrastructure only parses these
        // while registering (mirrors PostgresComposition's audit-observability case).
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:rabbitmq"] = "amqp://guest:guest@127.0.0.1:5672",
            ["ConnectionStrings:audit-db"] =
                "Host=127.0.0.1;Database=unused;Username=unused;Password=unused",
            ["ConnectionStrings:audit-archive"] = "Endpoint=http://127.0.0.1:1;AccessKey=audit;SecretKey=secret",
        });

        builder.AddAuditObservabilityInfrastructure();

        return builder.Services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    [Fact]
    public void No_registered_health_check_names_or_reaches_the_archive_store()
    {
        using var provider = Compose();
        using var scope = provider.CreateScope();

        var options = scope.ServiceProvider
            .GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value;

        List<string> offenders = [.. options.Registrations
            .Where(registration => registration.Name.Contains("blob", StringComparison.OrdinalIgnoreCase)
                || registration.Name.Contains("azure", StringComparison.OrdinalIgnoreCase)
                || registration.Name.Contains("s3", StringComparison.OrdinalIgnoreCase)
                || registration.Name.Contains("archive", StringComparison.OrdinalIgnoreCase)
                || registration.Factory(scope.ServiceProvider).GetType().Assembly.GetName().Name
                    is string assemblyName && assemblyName.StartsWith("HealthChecks.", StringComparison.Ordinal))
            .Select(registration => registration.Name)];

        offenders.ShouldBeEmpty(
            $"audit-observability registers a health check that names or reaches the archive store: {string.Join(", ", offenders)}. "
            + "A /health check says whether the process lives, not whether another system answers.");
    }
}
