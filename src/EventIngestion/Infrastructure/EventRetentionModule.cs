using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SmartSentinelEye.EventIngestion.Application.Retention;

namespace SmartSentinelEye.EventIngestion.Infrastructure;

internal static class EventRetentionModule
{
    internal static void BindOptions(IHostApplicationBuilder builder) =>
        builder.Services.AddOptions<EventRetentionOptions>()
            .Bind(builder.Configuration.GetSection(EventRetentionOptions.SectionName));
}
