using SmartSentinelEye.SystemVariables.Application.Resolution;

namespace SmartSentinelEye.SystemVariables.Infrastructure.Resolution;

/// <summary>Pushes one overlay's current texts in a transaction of its own.</summary>
public interface IOverlayTextCatchUp
{
    Task PushAsync(Guid overlay, UnpushedChange change, CancellationToken cancellationToken);
}
