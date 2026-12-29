using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SmartSentinelEye.EventIngestion.Application.Retention;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.EventIngestion.Infrastructure.Retention;

namespace SmartSentinelEye.EventIngestion.Infrastructure;

internal static class EventRetentionModule
{
    private const string BlobsConnectionName = "blobs";

    private static readonly TimeSpan LongestTimerDelay = TimeSpan.FromMilliseconds(uint.MaxValue - 1);

    public static void AddEventRetention(this IHostApplicationBuilder builder)
    {
        BindOptions(builder);

        // Ingest works without a store; the service then says once that nothing is archived (ADR-0210).
        if (!string.IsNullOrWhiteSpace(builder.Configuration.GetConnectionString(BlobsConnectionName)))
        {
            // The client's own health check would name the store on /health (ADR-0154).
            builder.AddAzureBlobServiceClient(BlobsConnectionName, static settings => settings.DisableHealthChecks = true);
            builder.Services.AddScoped<IEventDayArchive, BlobEventDayArchive>();
        }

        builder.Services
            .AddScoped<IEventDaySource, PostgresEventDaySource>()
            .AddScoped<IEventMonthInventory, PostgresEventMonthInventory>()
            .AddHostedService<EventRetentionHostedService>();
    }

    internal static void BindOptions(IHostApplicationBuilder builder) =>
        builder.Services.AddOptions<EventRetentionOptions>()
            .Bind(builder.Configuration.GetSection(EventRetentionOptions.SectionName))
            .Validate(
                options => options.Period >= Event.MaximumAge,
                $"{EventRetentionOptions.SectionName}:{nameof(EventRetentionOptions.Period)} must be at least "
                + $"{Event.MaximumAge}, the greatest age ingest accepts: a removed event sent again would be stored a second time.")
            .Validate(
                options => options.Interval > TimeSpan.Zero && options.Interval <= LongestTimerDelay,
                $"{EventRetentionOptions.SectionName}:{nameof(EventRetentionOptions.Interval)} must be greater than zero and at most "
                + $"{LongestTimerDelay}, the longest delay a timer accepts.")
            .ValidateOnStart();
}
