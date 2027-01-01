using SmartSentinelEye.AuditObservability.Application.Retention;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.AuditObservability.Application.Tests.Fakes;

public sealed class SingleHolderLock : IAuditRetentionLock
{
    public bool TakenElsewhere { get; set; }

    public bool Held { get; private set; }

    public int Taken { get; private set; }

    public Task<Option<IAsyncDisposable>> TryTakeAsync(CancellationToken cancellationToken)
    {
        if (TakenElsewhere || Held)
        {
            return Task.FromResult(Option<IAsyncDisposable>.None);
        }

        Held = true;
        Taken++;
        return Task.FromResult(Option<IAsyncDisposable>.Some(new Holder(this)));
    }

    private sealed class Holder(SingleHolderLock owner) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            owner.Held = false;
            return ValueTask.CompletedTask;
        }
    }
}
