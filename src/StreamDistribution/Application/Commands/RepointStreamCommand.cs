using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.StreamDistribution.Domain.Stream;

namespace SmartSentinelEye.StreamDistribution.Application.Commands;

/// <summary>
/// Re-points a camera's stream at its corrected address (spec 029 FR-013).
/// Keyed on the camera, because that is what the announcement carries and how
/// a stream is identified everywhere else in this context.
/// </summary>
/// <remarks>
/// <para>
/// Idempotent and ordered: the correction rides the outbox and can be
/// redelivered out of order, so a second delivery must re-point to the same
/// place and announce nothing new, and one made earlier than the change the
/// stream already applied is ignored (spec 385), by the camera version it was
/// made against where it carries one (spec 403).
/// </para>
/// <para>
/// A correction can arrive before the registration, so it carries what a stream
/// needs to be provisioned (ADR-0208). <c>None</c> means the change was not
/// applied: the stream is retired, or already holds a newer address.
/// </para>
/// </remarks>
public sealed record RepointStreamCommand(
    CameraIdentifier Camera,
    string RtspSourceUrl,
    SourceChangedAt ChangedAt,
    Option<SourceCameraVersion> CameraVersion,
    FabIdentifier Fab,
    OperatorIdentifier ChangedBy)
    : ICommand<Result<Option<StreamIdentifier>, RepointStreamError>>;
