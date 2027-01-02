using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.Shared.Kernel.Primitives;

namespace SmartSentinelEye.EventIngestion.Domain.SourceMode;

/// <summary>
/// Write-side repository for <see cref="SourceMode"/> declarations. The
/// ingest path does not use this — it reads through
/// <c>Application.Ingress.IEventTypeAdmissionSource</c> instead (plan.md §2,
/// §6.1).
/// </summary>
public interface ISourceModeRepository
{
    /// <summary>The pair's live declaration; an undeclared one is not found.</summary>
    Task<Option<SourceMode>> GetAsync(FabIdentifier fab, Source source, CancellationToken cancellationToken);

    /// <summary>The highest version any undeclared declaration of this pair reached, for the one that comes next.</summary>
    Task<Option<AggregateVersion>> FindReleasedVersionAsync(
        FabIdentifier fab, Source source, CancellationToken cancellationToken);

    void Add(SourceMode sourceMode);

    Task SaveAsync(CancellationToken cancellationToken);
}
