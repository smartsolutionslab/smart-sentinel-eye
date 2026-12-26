using SmartSentinelEye.StreamDistribution.Domain.Stream;

namespace SmartSentinelEye.StreamDistribution.Infrastructure.HealthWatcher;

/// <summary>What the health sweep reads of a stream before deciding what to report.</summary>
internal sealed record SweptStream(
    Guid Camera,
    MediaMtxPath Path,
    StreamState State,
    DegradedSince? DegradedSince,
    TranscodeMode TranscodeMode,
    LastSuccessAt? LastSuccessAt)
{
    private static readonly TimeSpan SuccessRecordInterval = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Whether a report would change nothing but a recent <see cref="LastSuccessAt"/> (ADR-0182).
    /// </summary>
    public bool AlreadyRecords(RtspPathHealth observation, DateTimeOffset now) =>
        observation.IsReady
        && State == StreamState.Healthy
        && TranscodeMode == observation.DetectedMode
        && LastSuccessAt is not null
        && IsRecent(now - LastSuccessAt.Value);

    // A negative age means the clock stepped back; writing corrects the stored time.
    private static bool IsRecent(TimeSpan age) => age >= TimeSpan.Zero && age < SuccessRecordInterval;
}
