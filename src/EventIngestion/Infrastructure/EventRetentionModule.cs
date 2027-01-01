using Amazon.S3;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SmartSentinelEye.EventIngestion.Application.Retention;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.EventIngestion.Infrastructure.Retention;
using SmartSentinelEye.Shared.ArchiveStore;
using SmartSentinelEye.Shared.Contracts.EventIngestion;
using Wolverine;
using Wolverine.RabbitMQ;

namespace SmartSentinelEye.EventIngestion.Infrastructure;

internal static class EventRetentionModule
{
    private const string ArchiveConnectionName = "event-archive";

    private static readonly TimeSpan LongestTimerDelay = TimeSpan.FromMilliseconds(uint.MaxValue - 1);

    public static void AddEventRetention(this IHostApplicationBuilder builder)
    {
        BindOptions(builder);

        // Ingest works without a store; the service then says once that nothing is archived (ADR-0210).
        var access = builder.Configuration.GetConnectionString(ArchiveConnectionName);
        if (!string.IsNullOrWhiteSpace(access))
        {
            // Built on first use, so that a wrong setting reaches the retention service and not the host.
            builder.Services
                .AddSingleton<IAmazonS3>(_ => ArchiveStoreAccess.CreateClient(ArchiveConnectionName, access))
                .AddScoped<IEventDayArchive, S3EventDayArchive>();
        }

        builder.Services
            .AddScoped<IEventDaySource, PostgresEventDaySource>()
            .AddScoped<IEventRetentionLock, PostgresEventRetentionLock>()
            .AddScoped<IEventMonthInventory, PostgresEventMonthInventory>()
            .AddHostedService<EventRetentionHostedService>();
    }

    /// <summary>
    /// Binds the audit queue from this side as well. An exchange without a queue drops what is sent to
    /// it, and the first run may come before the audit service has started once.
    /// </summary>
    public static void KeepRemovedMonthsForAudit(WolverineOptions options) =>
        options.ConfigureRabbitMq()
            .BindExchange(typeof(EventMonthArchivedV1).FullName!)
            .ToQueue($"audit-observability.{typeof(EventMonthArchivedV1).FullName}");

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
