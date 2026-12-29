using SmartSentinelEye.EventIngestion.Application.Retention;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.EventIngestion.Application.Tests.Fakes;

public sealed class SingleHolderLock : IEventRetentionLock
{
    public bool TakenElsewhere { get; set; }

    public bool Held { get; private set; }

    public Task<Option<IAsyncDisposable>> TryTakeAsync(CancellationToken cancellationToken)
    {
        Held = !TakenElsewhere;
        return Task.FromResult(Held ? Option<IAsyncDisposable>.Some(new Holder(this)) : Option<IAsyncDisposable>.None);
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
