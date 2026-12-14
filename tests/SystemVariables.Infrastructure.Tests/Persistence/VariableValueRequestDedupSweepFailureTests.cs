using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SmartSentinelEye.SystemVariables.Infrastructure.Persistence;
using SmartSentinelEye.SystemVariables.Infrastructure.Tests.Fakes;

namespace SmartSentinelEye.SystemVariables.Infrastructure.Tests.Persistence;

/// <summary>
/// The host also handles the value-request hot path, so a sweep that cannot
/// reach the database must log and carry on rather than fault the host. Port 1
/// refuses the connection at once, with no wait on the environment.
/// </summary>
public class VariableValueRequestDedupSweepFailureTests
{
    private const string UnreachableDatabase =
        "Host=127.0.0.1;Port=1;Database=unused;Username=unused;Password=unused";

    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task A_sweep_that_cannot_reach_the_database_logs_a_warning_and_keeps_running()
    {
        ServiceCollection services = new();
        services.AddDbContext<SystemVariablesDbContext>(options => options.UseNpgsql(UnreachableDatabase));
        var provider = services.BuildServiceProvider();
        CapturingLogger<VariableValueRequestDedupSweepHostedService> logger = new();
        var sweep = new VariableValueRequestDedupSweepHostedService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            TimeProvider.System,
            logger);

        await sweep.StartAsync(CancellationToken.None);
        var warned = await WaitForAsync(() => HasWarningWithException(logger));
        var stillRunning = sweep.ExecuteTask is { IsCompleted: false };
        await sweep.StopAsync(CancellationToken.None);

        warned.ShouldBeTrue("a failed pass must be logged at Warning with its exception");
        stillRunning.ShouldBeTrue("a failed pass must not end the background loop");
        logger.Entries.ShouldNotContain(entry => entry.Level >= LogLevel.Error);
    }

    // Indexed, not enumerated: the logger's list is appended to from the sweep's thread.
    private static bool HasWarningWithException(CapturingLogger<VariableValueRequestDedupSweepHostedService> logger)
    {
        for (var index = 0; index < logger.Entries.Count; index++)
        {
            var (level, _, exception) = logger.Entries[index];
            if (level == LogLevel.Warning && exception is not null)
            {
                return true;
            }
        }

        return false;
    }

    private static async Task<bool> WaitForAsync(Func<bool> condition)
    {
        using CancellationTokenSource deadline = new(Deadline);
        while (!condition())
        {
            if (deadline.IsCancellationRequested)
            {
                return false;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(25), CancellationToken.None);
        }

        return true;
    }
}
