using SmartSentinelEye.SystemVariables.Application.Resolution;
using SmartSentinelEye.SystemVariables.Infrastructure.Resolution;

namespace SmartSentinelEye.SystemVariables.Infrastructure.Tests.Fakes;

/// <summary>For tests of the seed itself, in which no change was missed.</summary>
internal sealed class NothingToCatchUp : IOverlayTextCatchUp
{
    public Task PushAsync(Guid overlay, UnpushedChange change, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
}
