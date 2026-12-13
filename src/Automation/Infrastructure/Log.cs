using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Logging;
using SmartSentinelEye.Automation.Domain.Rule;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Automation.Infrastructure;

[ExcludeFromCodeCoverage]
internal static partial class Log
{
    [LoggerMessage(Level = LogLevel.Information, Message = "Seeded rule cache with {Count} Active rule(s); {LeftOut} left out because they do not compile.")]
    public static partial void SeededRuleCache(this ILogger logger, int count, int leftOut);

    [LoggerMessage(Level = LogLevel.Error, Message = "Rule {Rule} '{Name}' in fab {Fab} does not compile and was left out of the rule cache; it will not fire until it is archived and recreated.")]
    public static partial void LeftUncompilableRuleOutOfCache(this ILogger logger, Exception exception, RuleIdentifier rule, RuleName name, FabIdentifier fab);

    [LoggerMessage(Level = LogLevel.Error, Message = "Rule cache seeding failed; the cache may be incomplete, and rules not seeded stay out until they are published again or the service restarts.")]
    public static partial void RuleCacheSeedingFailed(this ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Applying Automation EF Core migrations.")]
    public static partial void ApplyingMigrations(this ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Automation migrations applied.")]
    public static partial void MigrationsApplied(this ILogger logger);
}
