using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.StreamDistribution.Domain.Stream;

namespace SmartSentinelEye.StreamDistribution.Application.Commands;

/// <summary>
/// Reconciles a Stream's stored state with the SFU's observed health.
/// On every sweep <c>StreamHealthWatcher</c> sends one for each stream it could
/// observe, except an unchanged healthy one it reported less than 30 seconds
/// ago; the aggregate decides what is a transition.
/// </summary>
public sealed record ReportStreamHealthCommand(
    CameraIdentifier Camera,
    RtspPathHealth Observation,
    bool DeclareOffline)
    : ICommand<Result<StreamState, ReportStreamHealthError>>;
