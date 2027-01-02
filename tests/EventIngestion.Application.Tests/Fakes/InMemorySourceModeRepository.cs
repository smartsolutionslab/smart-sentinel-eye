using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.EventIngestion.Domain.SourceMode;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.Shared.Kernel.Primitives;
using SmartSentinelEye.Shared.Kernel.Tests;

namespace SmartSentinelEye.EventIngestion.Application.Tests.Fakes;

/// <summary>
/// Stands in for <c>SourceModeRepository</c> plus
/// <c>AggregateVersionInterceptor</c>, mirroring
/// <c>InMemoryRegisteredEventTypeRepository</c> (ADR-0054, no mocking
/// framework).
/// </summary>
public sealed class InMemorySourceModeRepository : ISourceModeRepository
{
    private readonly List<SourceMode> sourceModes = [];
    private readonly HashSet<Guid> persisted = [];

    public IReadOnlyList<SourceMode> SourceModes => [.. sourceModes.Where(sourceMode => sourceMode.UndeclaredAt is null)];

    /// <summary>
    /// Places a mode that already exists in the database, at
    /// <paramref name="version"/>. Distinct from <see cref="Add"/>, which is
    /// the production path for a row being created now.
    /// </summary>
    public void Seed(SourceMode sourceMode, int version = 0)
    {
        Ensure.That(sourceMode).IsNotNull();

        AggregateVersions.SetTo(sourceMode, version);

        sourceModes.Add(sourceMode);
        persisted.Add(sourceMode.Id.Value);
        sourceMode.ClearPendingEvents();
    }

    public Task<Option<SourceMode>> GetAsync(FabIdentifier fab, Source source, CancellationToken cancellationToken)
    {
        var found = SourceModes.SingleOrDefault(
            sourceMode => sourceMode.Fab == fab && sourceMode.Source == source);

        return Task.FromResult(found is null
            ? Option<SourceMode>.None
            : Option<SourceMode>.Some(found));
    }

    public Task<Option<AggregateVersion>> FindReleasedVersionAsync(
        FabIdentifier fab, Source source, CancellationToken cancellationToken)
    {
        var released = sourceModes
            .Where(sourceMode => sourceMode.Fab == fab && sourceMode.Source == source)
            .Where(sourceMode => sourceMode.UndeclaredAt is not null)
            .MaxBy(sourceMode => sourceMode.Version.Value);

        return Task.FromResult(released is null
            ? Option<AggregateVersion>.None
            : Option<AggregateVersion>.Some(released.Version));
    }

    public void Add(SourceMode sourceMode)
    {
        Ensure.That(sourceMode).IsNotNull();
        sourceModes.Add(sourceMode);
    }

    public int SaveCallCount { get; private set; }

    public Task SaveAsync(CancellationToken cancellationToken)
    {
        SaveCallCount++;
        foreach (var sourceMode in sourceModes)
        {
            var wasAlreadyPersisted = !persisted.Add(sourceMode.Id.Value);
            if (wasAlreadyPersisted && sourceMode.PendingEvents.Count > 0)
            {
                AggregateVersions.Bump(sourceMode);
            }

            sourceMode.ClearPendingEvents();
        }

        return Task.CompletedTask;
    }
}
