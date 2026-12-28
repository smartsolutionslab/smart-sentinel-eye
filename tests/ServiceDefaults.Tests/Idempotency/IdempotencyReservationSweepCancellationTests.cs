using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SmartSentinelEye.ServiceDefaults.Idempotency;

namespace SmartSentinelEye.ServiceDefaults.Tests.Idempotency;

public class IdempotencyReservationSweepCancellationTests
{
    [Fact]
    public async Task A_pass_cancelled_by_someone_else_does_not_end_the_sweep()
    {
        CancelledScopes scopes = new();
        using IdempotencyReservationSweepHostedService<DbContext> sweep = new(
            scopes,
            TimeProvider.System,
            Options.Create(new IdempotencyReservationSweepOptions { TickInterval = TimeSpan.FromMilliseconds(5) }),
            NullLogger<IdempotencyReservationSweepHostedService<DbContext>>.Instance);

        await sweep.StartAsync(CancellationToken.None);
        await Task.WhenAny(scopes.SecondPass, sweep.ExecuteTask!, Task.Delay(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));

        scopes.SecondPass.IsCompleted.ShouldBeTrue("the sweep must run again after a cancellation it did not ask for");
        await sweep.StopAsync(CancellationToken.None);
        sweep.ExecuteTask!.IsCompletedSuccessfully.ShouldBeTrue("our own stopping token still ends the sweep quietly");
    }

    private sealed class CancelledScopes : IServiceScopeFactory
    {
        private readonly TaskCompletionSource secondPass = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int passes;

        public Task SecondPass => secondPass.Task;

        public IServiceScope CreateScope()
        {
            if (Interlocked.Increment(ref passes) == 2)
            {
                secondPass.SetResult();
            }

            throw new TaskCanceledException("a timeout inside the pass");
        }
    }
}
