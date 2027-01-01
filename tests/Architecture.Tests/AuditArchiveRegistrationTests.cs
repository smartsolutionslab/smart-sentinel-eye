using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SmartSentinelEye.AuditObservability.Application.Retention;
using SmartSentinelEye.AuditObservability.Infrastructure;
using SmartSentinelEye.AuditObservability.Infrastructure.Archive;

namespace SmartSentinelEye.Architecture.Tests;

/// <summary>Audit rows are recorded whatever the setting of the archive is, so none may stop the host (ADR-0213).</summary>
public class AuditArchiveRegistrationTests
{
    [Fact]
    public void The_archive_setting_gives_the_service_an_archive()
    {
        using var provider = Compose("Endpoint=http://127.0.0.1:1;AccessKey=audit;SecretKey=secret");
        using var scope = provider.CreateScope();

        scope.ServiceProvider.GetService<IAuditChunkArchiver>().ShouldBeOfType<S3AuditChunkArchiver>();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public void Without_the_setting_the_service_composes_and_has_no_archive(string? setting)
    {
        using var provider = Compose(setting);
        using var scope = provider.CreateScope();

        scope.ServiceProvider.GetService<IAuditChunkArchiver>().ShouldBeNull();
    }

    [Fact]
    public void A_wrong_setting_is_named_without_its_secret_once_the_archive_is_asked_for()
    {
        using var provider = Compose("Endpoint=not-an-address;AccessKey=audit;SecretKey=do-not-log-me");
        using var scope = provider.CreateScope();

        var failure = Should.Throw<Exception>(() => scope.ServiceProvider.GetService<IAuditChunkArchiver>());

        failure.ToString().ShouldContain("audit-archive");
        failure.ToString().ShouldNotContain("do-not-log-me");
    }

    private static ServiceProvider Compose(string? setting)
    {
        var builder = Host.CreateEmptyApplicationBuilder(null);
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:rabbitmq"] = "amqp://guest:guest@127.0.0.1:5672",
            ["ConnectionStrings:audit-db"] = "Host=127.0.0.1;Database=unused;Username=unused;Password=unused",

            // What a service without an archive had to have until now.
            ["ConnectionStrings:blobs"] = "UseDevelopmentStorage=true",
            ["ConnectionStrings:audit-archive"] = setting,
        });

        builder.AddAuditObservabilityInfrastructure();

        return builder.Services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }
}
