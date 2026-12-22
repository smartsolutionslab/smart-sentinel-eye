using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using SmartSentinelEye.EventIngestion.Application.Ingress;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Tests;

public class IngestRetryOptionsValidationTests
{
    [Theory]
    [InlineData("InitialBackoff", "00:00:00")]
    [InlineData("InitialBackoff", "-00:00:01")]
    [InlineData("MaximumBackoff", "00:00:00.1000000")]
    [InlineData("MaximumBackoff", "50.00:00:00")]
    [InlineData("MaximumRetryWindow", "-00:00:01")]
    public async Task The_host_refuses_to_start_on_an_invalid_retry_setting_and_names_it(string key, string value)
    {
        using var host = HostWith(key, value);

        var refused = await Should.ThrowAsync<OptionsValidationException>(() => host.StartAsync());

        refused.Message.ShouldContain($"EventIngestion:IngestRetry:{key}");
    }

    [Theory]
    [InlineData("InitialBackoff", "00:00:10")]
    [InlineData("MaximumBackoff", "00:00:00.2000000")]
    [InlineData("MaximumBackoff", "49.17:02:47.2940000")]
    [InlineData("MaximumRetryWindow", "00:01:30")]
    public async Task A_valid_retry_setting_does_not_stop_the_host(string key, string value)
    {
        using var host = HostWith(key, value);

        await Should.NotThrowAsync(() => host.StartAsync());
    }

    private static IHost HostWith(string key, string value)
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration[$"{IngestRetryOptions.SectionName}:{key}"] = value;
        EventIngestionInfrastructureModule.BindIngestRetryOptions(builder);

        return builder.Build();
    }
}
