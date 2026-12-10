using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.StreamDistribution.Domain.Stream;

namespace SmartSentinelEye.StreamDistribution.Infrastructure.Reconciler;

/// <summary>
/// The database reads the source repair and the missing-path re-add need, behind
/// a seam so both are testable without a database (ADR-0103).
/// </summary>
internal interface IStreamSourceSnapshot
{
    /// <summary>The committed source of every non-retired stream, by path.</summary>
    Task<IReadOnlyDictionary<MediaMtxPath, StreamSourceUrl>> ListLiveSourcesAsync(CancellationToken cancellationToken);

    /// <summary>The committed source of one path; none when the stream is retired or gone.</summary>
    Task<Option<StreamSourceUrl>> ReadCommittedSourceAsync(MediaMtxPath path, CancellationToken cancellationToken);
}
