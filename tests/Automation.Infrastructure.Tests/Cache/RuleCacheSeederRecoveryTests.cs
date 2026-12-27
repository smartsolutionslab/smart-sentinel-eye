using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SmartSentinelEye.Automation.Infrastructure.Cache;
using SmartSentinelEye.Automation.Infrastructure.Persistence;

namespace SmartSentinelEye.Automation.Infrastructure.Tests.Cache;

public class RuleCacheSeederRecoveryTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_failed_seeding_is_tried_again_so_the_rules_come_back_without_a_restart(bool cancelledByTheDriver)
    {
        UnavailableDatabase database = new(
            cancelledByTheDriver ? new OperationCanceledException() : new InvalidOperationException("the database is starting up"));
        RuleCacheSeederHostedService seeder = new(
            database, new InMemoryRuleCache(), NullLogger<RuleCacheSeederHostedService>.Instance);

        await seeder.StartAsync(CancellationToken.None);
        await Task.WhenAny(database.ThirdRead, Task.Delay(TimeSpan.FromSeconds(15), CancellationToken.None));
        await seeder.StopAsync(CancellationToken.None);

        database.Reads.ShouldBeGreaterThan(2, "a failed read leaves every active rule silent until someone restarts the service");
    }

    private sealed class UnavailableDatabase(Exception later) : IDbContextFactory<AutomationDbContext>
    {
        private readonly TaskCompletionSource thirdRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int reads;

        public int Reads => Volatile.Read(ref reads);

        public Task ThirdRead => thirdRead.Task;

        public AutomationDbContext CreateDbContext() => throw new NotSupportedException();

        public Task<AutomationDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
        {
            var read = Interlocked.Increment(ref reads);
            if (read > 2)
            {
                thirdRead.TrySetResult();
            }

            return Task.FromException<AutomationDbContext>(
                read == 1 ? new InvalidOperationException("the database is starting up") : later);
        }
    }
}
