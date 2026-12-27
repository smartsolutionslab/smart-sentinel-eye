using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.StreamDistribution.Domain.Stream;

namespace SmartSentinelEye.StreamDistribution.Application.Commands;

/// <summary>
/// Retires the stream belonging to a retired camera (spec 028 FR-008). Keyed on
/// the camera because that is what the announcement carries, and because a
/// stream is identified by its camera everywhere else in this context.
///
/// <para>
/// Idempotent: the retirement rides the outbox and can be redelivered, so a
/// second delivery must be a no-op rather than a second announcement.
/// </para>
///
/// <para>
/// A retirement can arrive before the registration, so it carries what a stream
/// needs to be recorded as retired (ADR-0208). <c>None</c> means there was no
/// stream and none could be recorded, which no redelivery would change.
/// </para>
/// </summary>
public sealed record RetireStreamCommand(
    CameraIdentifier Camera,
    FabIdentifier Fab,
    Option<string> RtspSourceUrl,
    OperatorIdentifier RetiredBy)
    : ICommand<Result<Option<StreamIdentifier>, RetireStreamError>>;
