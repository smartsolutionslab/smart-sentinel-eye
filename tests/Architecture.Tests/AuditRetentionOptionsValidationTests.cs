using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using SmartSentinelEye.AuditObservability.Application.Retention;
using SmartSentinelEye.AuditObservability.Infrastructure;

namespace SmartSentinelEye.Architecture.Tests;

public class AuditRetentionOptionsValidationTests
{
    [Theory]
    [InlineData("TickInterval", "00:00:00")]
    [InlineData("TickInterval", "-00:00:01")]
    [InlineData("TickInterval", "60.00:00:00")]
    [InlineData("RetentionWindow", "00:00:00")]
    [InlineData("RetentionWindow", "-1.00:00:00")]
    public async Task The_host_refuses_to_start_on_an_invalid_retention_setting_and_names_it(string key, string value)
    {
        using var host = HostWith(key, value);

        var refused = await Should.ThrowAsync<OptionsValidationException>(() => host.StartAsync());

        refused.Message.ShouldContain($"AuditObservability:Retention:{key}");
    }

    [Theory]
    [InlineData("TickInterval", "00:00:00.0010000")]
    [InlineData("TickInterval", "49.17:02:47.2940000")]
    [InlineData("RetentionWindow", "90.00:00:00")]
    public async Task A_valid_retention_setting_does_not_stop_the_host(string key, string value)
    {
        using var host = HostWith(key, value);

        await Should.NotThrowAsync(() => host.StartAsync());
    }

    private static IHost HostWith(string key, string value)
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration[$"{AuditRetentionOptions.SectionName}:{key}"] = value;
        AuditObservabilityInfrastructureModule.BindRetentionOptions(builder);

        return builder.Build();
    }
}
