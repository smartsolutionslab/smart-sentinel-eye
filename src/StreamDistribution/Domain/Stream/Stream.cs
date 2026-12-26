#nullable enable
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.StreamDistribution.Domain.Stream.Events;

namespace SmartSentinelEye.StreamDistribution.Domain.Stream;

/// <summary>
/// Aggregate root for a live stream. One Stream per registered camera; the
/// camera reference is value-copied across the context boundary
/// (<see cref="CameraIdentifier"/>). Carries the four-state machine
/// (Provisioning → Healthy → Degraded → Offline + recovery edges) per spec
/// 002 FR-004. Invalid transitions throw; handlers translate to
/// <c>Result.Failure</c>.
///
/// <para>
/// <see cref="LastSuccessAt"/> and <see cref="LastError"/> use nullable
/// reference types rather than <c>Option&lt;T&gt;</c> per ADR-0048. The
/// deviation is documented inline: EF Core's value-converter API for
/// <c>Option&lt;T&gt; ↔ T?</c> requires the internal-API
/// <c>convertsNulls</c> overload (EF1001), and the canonical model-metadata
/// override (<c>IsNullable = true</c> on a non-nullable property) is
/// rejected at runtime. Nullable types are pragmatic for these two
/// EF-persisted columns; <c>Option&lt;T&gt;</c> stays the rule for
/// invariant-bearing fields.
/// </para>
/// </summary>
public sealed class Stream : AggregateRoot<StreamIdentifier>
{
    /// <summary>
    /// The fab this stream's camera belongs to (spec 016). A stream's fab is
    /// its camera's, fixed at provisioning: there is no setter and no method
    /// that writes it, so FR-002 (the two never differ) is a guarantee of the
    /// aggregate rather than a rule its callers keep.
    /// </summary>
    public FabIdentifier Fab { get; private set; } = null!;

    public CameraIdentifier Camera { get; private set; }

    public MediaMtxPath Path { get; private set; } = null!;

    /// <summary>
    /// The RTSP source this path pulls. Persisted so the startup reconciler can
    /// re-create the path in MediaMTX after it loses its runtime configuration.
    /// </summary>
    public StreamSourceUrl SourceUrl { get; private set; } = null!;

    public StreamState State { get; private set; } = null!;

    public TranscodeMode TranscodeMode { get; private set; } = null!;

    public LastSuccessAt? LastSuccessAt { get; private set; }

    public StreamError? LastError { get; private set; }

    /// <summary>
    /// When the stream entered Degraded; null in every other state. Persisted so
    /// the five-minute Offline window survives a restart. A row written Degraded
    /// before it existed is null and starts its window at the next report.
    /// </summary>
    public DegradedSince? DegradedSince { get; private set; }

    /// <summary>
    /// The CameraCatalog-stamped instant of the address change this stream last
    /// applied (spec 385). Null for rows written before it and for streams never
    /// re-pointed, in which case any change applies (ADR-0048 carve-out, as
    /// <see cref="LastSuccessAt"/>).
    /// </summary>
    public SourceChangedAt? SourceChangedAt { get; private set; }

    /// <summary>
    /// The PreviousVersion of the address change this stream last applied (spec
    /// 403). Null for rows written before it, for streams never re-pointed, and
    /// after a change that carried none.
    /// </summary>
    public SourceCameraVersion? SourceCameraVersion { get; private set; }

    public Provisioning Provisioning { get; private set; } = null!;

    private Stream() { }

    public static Stream Provision(
        FabIdentifier fab,
        CameraIdentifier camera,
        StreamSourceUrl sourceUrl,
        OperatorIdentifier provisionedBy,
        IClock clock)
    {
        Ensure.That(fab).IsNotNull();
        Ensure.That(sourceUrl).IsNotNull();
        Ensure.That(clock).IsNotNull();

        var path = MediaMtxPath.For(camera);
        var now = clock.UtcNow;
        Stream stream = new()
        {
            Id = StreamIdentifier.New(),
            Fab = fab,
            Camera = camera,
            Path = path,
            SourceUrl = sourceUrl,
            State = StreamState.Provisioning,
            TranscodeMode = TranscodeMode.Unknown,
            LastSuccessAt = null,
            LastError = null,
            Provisioning = Provisioning.From(ProvisionedAt.From(now), provisionedBy),
        };

        stream.Raise(new StreamProvisionedDomainEvent(
            Stream: stream.Id,
            Camera: camera,
            Path: path,
            ProvisionedAt: now,
            ProvisionedBy: provisionedBy));

        return stream;
    }

    /// <summary>
    /// Retires the stream because its camera was retired (spec 028 FR-008).
    /// Terminal, and the row is kept — retirement records that hardware
    /// <em>was</em> there.
    ///
    /// <para>
    /// Idempotent for the same reason retiring a camera is: the announcement
    /// rides the outbox and can be redelivered, and a second call must not
    /// raise a second time. Any state can be retired — a camera can be pulled
    /// off the wall while its stream is healthy, degraded, offline or still
    /// provisioning.
    /// </para>
    /// </summary>
    public void Retire(IClock clock)
    {
        Ensure.That(clock).IsNotNull();

        if (State == StreamState.Retired)
        {
            return;
        }

        var previous = State;
        var now = clock.UtcNow;

        LastError = null;
        DegradedSince = null;
        State = StreamState.Retired;

        Raise(new StreamHealthChangedDomainEvent(
            Stream: Id,
            Camera: Camera,
            Fab: Fab,
            FromState: previous,
            ToState: StreamState.Retired,
            ChangedAt: now,
            Error: null));
    }

    /// <summary>
    /// Re-points the stream at a corrected source, because its camera's
    /// address changed (spec 029 FR-013).
    ///
    /// <para>
    /// The <see cref="Path"/> deliberately does not change. It derives from the
    /// camera identifier, which is immutable, so a correction moves what the
    /// path pulls from and nothing a viewer holds — anyone already watching
    /// keeps watching (FR-014). That is also why this is a re-point rather
    /// than a tear-down and re-provision.
    /// </para>
    ///
    /// <para>
    /// Idempotent, ordered and terminal-safe. The announcement rides the outbox
    /// and can be redelivered out of order, so a change made earlier than the
    /// one already applied is refused (returns <c>false</c>). Earlier is decided
    /// by the camera version the change was made against (spec 403): when both
    /// this change and the recorded one carry a version, the lower is older; a
    /// versioned change over a record without a version always applies; a change
    /// without a version is ordered by its <c>ChangedAt</c> (spec 385). An equal
    /// or newer change applies, and records its stamp and version even when the
    /// URL is unchanged: otherwise a reordered A to B to A pair would end on B.
    /// A retired stream refuses, mirroring the health reports, because
    /// re-pointing hardware that has been retired changes nothing except the
    /// record.
    /// </para>
    /// </summary>
    public bool RepointTo(
        StreamSourceUrl sourceUrl,
        SourceChangedAt changedAt,
        Option<SourceCameraVersion> cameraVersion,
        IClock clock)
    {
        Ensure.That(sourceUrl).IsNotNull();
        Ensure.That(changedAt).IsNotNull();
        Ensure.That(clock).IsNotNull();
        EnsureNotRetired(nameof(RepointTo));

        if (IsOlderThanRecorded(changedAt, cameraVersion))
        {
            return false;
        }

        SourceChangedAt = changedAt;
        SourceCameraVersion = cameraVersion.HasValue ? cameraVersion.Value : null;
        SourceUrl = sourceUrl;
        return true;
    }

    private bool IsOlderThanRecorded(SourceChangedAt changedAt, Option<SourceCameraVersion> cameraVersion)
    {
        if (cameraVersion.HasValue)
        {
            return SourceCameraVersion is not null && cameraVersion.Value < SourceCameraVersion;
        }

        return SourceChangedAt is not null && changedAt < SourceChangedAt;
    }

    public void ReportHealthy(TranscodeMode detectedMode, IClock clock)
    {
        Ensure.That(detectedMode).IsNotNull();
        Ensure.That(clock).IsNotNull();
        EnsureNotRetired(nameof(ReportHealthy));

        var previous = State;
        var now = clock.UtcNow;

        TranscodeMode = detectedMode;
        LastSuccessAt = LastSuccessAt.From(now);
        LastError = null;
        DegradedSince = null;
        State = StreamState.Healthy;

        if (previous != StreamState.Healthy)
        {
            Raise(new StreamHealthChangedDomainEvent(
                Stream: Id,
                Camera: Camera,
                Fab: Fab,
                FromState: previous,
                ToState: StreamState.Healthy,
                ChangedAt: now,
                Error: null));
        }
    }

    public void ReportDegraded(StreamError error, IClock clock)
    {
        Ensure.That(error).IsNotNull();
        Ensure.That(clock).IsNotNull();
        EnsureNotRetired(nameof(ReportDegraded));

        // Only a healthy report leads out of Offline.
        if (State == StreamState.Offline)
        {
            return;
        }

        var previous = State;
        var now = clock.UtcNow;

        LastError = error;
        DegradedSince ??= DegradedSince.From(now);
        State = StreamState.Degraded;

        if (previous != StreamState.Degraded)
        {
            Raise(new StreamHealthChangedDomainEvent(
                Stream: Id,
                Camera: Camera,
                Fab: Fab,
                FromState: previous,
                ToState: StreamState.Degraded,
                ChangedAt: now,
                Error: error));
        }
    }

    public void ReportOffline(StreamError error, IClock clock)
    {
        Ensure.That(error).IsNotNull();
        Ensure.That(clock).IsNotNull();
        EnsureNotRetired(nameof(ReportOffline));

        if (State != StreamState.Degraded && State != StreamState.Offline)
        {
            throw new InvalidOperationException($"Stream {Id} cannot transition from {State} directly to Offline; must pass through Degraded.");
        }

        var previous = State;
        var now = clock.UtcNow;

        LastError = error;
        DegradedSince = null;
        State = StreamState.Offline;

        if (previous != StreamState.Offline)
        {
            Raise(new StreamHealthChangedDomainEvent(
                Stream: Id,
                Camera: Camera,
                Fab: Fab,
                FromState: previous,
                ToState: StreamState.Offline,
                ChangedAt: now,
                Error: error));
        }
    }

    /// <summary>
    /// Retirement is terminal, and this is what makes it so. The watcher and a
    /// retirement race by construction: a sweep can read a stream, probe
    /// MediaMTX, and come back to report on it after the retirement committed.
    /// Before this guard <c>ReportHealthy</c> set <see cref="State"/>
    /// unconditionally, so that late probe would quietly move a retired stream
    /// back to Healthy and the watcher would resume announcing about hardware
    /// that no longer exists.
    ///
    /// <para>
    /// Throws rather than returning quietly: a health report on a retired
    /// stream is a caller that has not caught up, and the command handler
    /// translates the failure. Swallowing it would make the resurrection
    /// unobservable, which is the property that made it worth guarding.
    /// </para>
    /// </summary>
    private void EnsureNotRetired(string behaviour)
    {
        if (State == StreamState.Retired)
        {
            throw new InvalidOperationException(
                $"Stream {Id} is retired; {behaviour} cannot change a retired stream's state.");
        }
    }
}
