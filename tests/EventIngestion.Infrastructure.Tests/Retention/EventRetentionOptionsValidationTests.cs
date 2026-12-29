using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using SmartSentinelEye.EventIngestion.Application.Retention;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Tests.Retention;

public class EventRetentionOptionsValidationTests
{
    [Theory]
    [InlineData("Period", "89.23:59:59")]
    [InlineData("Interval", "00:00:00")]
    [InlineData("Interval", "50.00:00:00")]
    public async Task The_host_refuses_to_start_on_an_invalid_retention_setting_and_names_it(string key, string value)
    {
        using var host = HostWith(key, value);

        var refused = await Should.ThrowAsync<OptionsValidationException>(() => host.StartAsync());

        refused.Message.ShouldContain($"EventIngestion:Retention:{key}");
    }

    [Theory]
    [InlineData("Period", "90.00:00:00")]
    [InlineData("Period", "365.00:00:00")]
    [InlineData("Interval", "00:01:00")]
    public async Task A_valid_retention_setting_does_not_stop_the_host(string key, string value)
    {
        using var host = HostWith(key, value);

        await Should.NotThrowAsync(() => host.StartAsync());
    }

    [Fact]
    public void Events_stay_90_days_unless_configured_otherwise()
    {
        using var host = HostWith("Interval", "1.00:00:00");

        host.Services.GetRequiredService<IOptions<EventRetentionOptions>>().Value.Period.ShouldBe(TimeSpan.FromDays(90));
    }

    private static IHost HostWith(string key, string value)
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration[$"{EventRetentionOptions.SectionName}:{key}"] = value;
        EventRetentionModule.BindOptions(builder);

        return builder.Build();
    }
}
