using Amazon.S3;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SmartSentinelEye.AuditObservability.Application.Retention;
using SmartSentinelEye.AuditObservability.Infrastructure.Archive;
using SmartSentinelEye.AuditObservability.Infrastructure.Persistence;
using SmartSentinelEye.Shared.ArchiveStore;

namespace SmartSentinelEye.AuditObservability.Infrastructure;

internal static class AuditRetentionModule
{
    private const string ArchiveConnectionName = "audit-archive";

    private static readonly TimeSpan ShortestTimerPeriod = TimeSpan.FromMilliseconds(1);
    private static readonly TimeSpan LongestTimerPeriod = TimeSpan.FromMilliseconds(uint.MaxValue - 1);

    public static void AddAuditRetention(this IHostApplicationBuilder builder)
    {
        BindOptions(builder);

        // Audit rows are recorded without a store; the service then says once that nothing is archived.
        var access = builder.Configuration.GetConnectionString(ArchiveConnectionName);
        if (!string.IsNullOrWhiteSpace(access))
        {
            // Built on first use, so that a wrong setting reaches the retention service and not the host.
            builder.Services
                .AddSingleton<IAmazonS3>(_ => ArchiveStoreAccess.CreateClient(ArchiveConnectionName, access))
                .AddScoped<IAuditChunkArchiver, S3AuditChunkArchiver>();
        }

        builder.Services
            .AddScoped<IAuditRetentionLock, PostgresAuditRetentionLock>()
            .AddScoped<IAuditChunkInventory, TimescaleAuditChunkInventory>()
            .AddHostedService<AuditRetentionHostedService>();
    }

    internal static void BindOptions(IHostApplicationBuilder builder)
    {
        builder.Services.AddOptions<AuditRetentionOptions>()
            .Bind(builder.Configuration.GetSection(AuditRetentionOptions.SectionName))
            .Validate(
                options => options.TickInterval >= ShortestTimerPeriod && options.TickInterval <= LongestTimerPeriod,
                $"{AuditRetentionOptions.SectionName}:{nameof(AuditRetentionOptions.TickInterval)} must be between "
                + $"{ShortestTimerPeriod} and {LongestTimerPeriod}, the range a periodic timer accepts.")
            .Validate(
                options => options.RetentionWindow > TimeSpan.Zero,
                $"{AuditRetentionOptions.SectionName}:{nameof(AuditRetentionOptions.RetentionWindow)} must be greater than zero: "
                + "anything else archives and drops the chunk still being written.")
            .ValidateOnStart();
    }
}
