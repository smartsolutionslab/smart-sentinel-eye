using System.Net.Sockets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SmartSentinelEye.Shared.Contracts;
using SmartSentinelEye.Shared.Contracts.AuditObservability;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.AuditObservability.Application.Retention;

/// <summary>
/// Archives each chunk past its retention, announces it, and then drops it. The drop keeps a chunk
/// that gained rows since its archive.
/// </summary>
public sealed class AuditRetentionHostedService(
    IServiceScopeFactory scopeFactory,
    IClock clock,
    TimeProvider timeProvider,
    IOptions<AuditRetentionOptions> options,
    IJourneyOrigin journeys,
    ILogger<AuditRetentionHostedService> logger)
    : BackgroundService
{
    /// <summary>
    /// What the journey is called wherever someone goes looking for it.
    /// </summary>
    private const string OriginName = "archive audit chunk";

    private static readonly TimeSpan FirstRetryDelay = TimeSpan.FromMinutes(5);

    // Each retry may read a month of rows again.
    private static readonly TimeSpan LongestRetryDelay = TimeSpan.FromHours(1);

    // Content hash per announced chunk that is not dropped yet, so a failed drop does not announce the chunk again.
    // Lost on a restart, which costs a second announcement rather than none.
    private readonly Dictionary<Guid, string> announcedChunks = [];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!HasUsableArchive())
        {
            return;
        }

        var opts = options.Value;
        logger.RetentionWorkerStarted(opts.RetentionWindow, opts.TickInterval);

        var retryDelay = FirstRetryDelay;
        using PeriodicTimer timer = new(opts.TickInterval, timeProvider);
        try
        {
            // Run once at startup so a restart catches up immediately.
            do
            {
                var succeeded = await RunOnceSafelyAsync(stoppingToken);
                var nextWait = succeeded || opts.TickInterval < retryDelay ? opts.TickInterval : retryDelay;
                retryDelay = succeeded ? FirstRetryDelay : Shorter(retryDelay * 2, LongestRetryDelay);

                // Setting the period restarts the wait. Without that, a retry would follow a long failed run at once.
                if (!succeeded || timer.Period != nextWait)
                {
                    timer.Period = nextWait;
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // expected on shutdown
        }
    }

    private static TimeSpan Shorter(TimeSpan one, TimeSpan other) => one < other ? one : other;

    private bool HasUsableArchive()
    {
        using var scope = scopeFactory.CreateScope();
        try
        {
            if (scope.ServiceProvider.GetService<IAuditChunkArchiver>() is not null)
            {
                return true;
            }

            logger.AuditRetentionWithoutArchive();
        }
        catch (Exception exception)
        {
            // Said now, not when the first chunk is due, which is months after the setting was made.
            logger.AuditArchiveSetWrongly(exception);
        }

        return false;
    }

    // An escaping exception would stop the host (BackgroundServiceExceptionBehavior.StopHost).
    private async Task<bool> RunOnceSafelyAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await RunOnceAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (cancellationToken.IsCancellationRequested)
        {
            logger.RetentionSweepInterrupted(exception);
            return false;
        }
        catch (Exception exception)
        {
            logger.RetentionSweepFailed(exception);
            return false;
        }
    }

    /// <summary>
    /// One run over every chunk past its retention. False when another process is at it or a chunk has failed.
    /// </summary>
    public async Task<bool> RunOnceAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var taken = await scope.ServiceProvider.GetRequiredService<IAuditRetentionLock>().TryTakeAsync(cancellationToken);
        if (!taken.HasValue)
        {
            logger.AuditRetentionRunsElsewhere();
            return false;
        }

        await using var held = taken.Value;
        return await ProcessChunksAsync(cancellationToken);
    }

    private async Task<bool> ProcessChunksAsync(CancellationToken cancellationToken)
    {
        var opts = options.Value;
        var boundary = clock.UtcNow.Subtract(opts.RetentionWindow);

        // The inventory, archiver, and event bus are scoped (they own a
        // DbContext / outbox session); this hosted service is a singleton,
        // so resolve them inside a scope rather than injecting them into
        // the constructor. The listing is one read and gets one scope.
        IReadOnlyList<AuditChunk> chunks;
        using (var listing = scopeFactory.CreateScope())
        {
            chunks = await listing.ServiceProvider
                .GetRequiredService<IAuditChunkInventory>()
                .ListChunksOlderThanAsync(boundary, cancellationToken);
        }

        if (chunks.Count == 0)
        {
            logger.RetentionSweepNoChunks(boundary);
            return true;
        }

        logger.RetentionSweepChunksToArchive(boundary, chunks.Count);

        var finished = true;
        foreach (var chunk in chunks)
        {
            // A scope per chunk, not one for the sweep (#1801). ArchiveAndDropAsync
            // publishes through the scoped outbox and then commits it, once per
            // chunk; sharing one scope across the loop meant every chunk after the
            // first published into an already-flushed message context. The chunk
            // was still exported and still dropped — only the announcement was
            // lost, with no exception, no outbox row and nothing in the log.
            //
            // Measured, not inferred: two aged chunks in one sweep produced two
            // archives, zero chunks left past the boundary, and one
            // AuditChunkArchivedV1.
            using var perChunk = scopeFactory.CreateScope();
            RetentionDependencies deps = new(
                perChunk.ServiceProvider.GetRequiredService<IAuditChunkInventory>(),
                perChunk.ServiceProvider.GetRequiredService<IAuditChunkArchiver>(),
                perChunk.ServiceProvider.GetRequiredService<IEventBus>(),
                perChunk.ServiceProvider.GetRequiredService<ITransactionalCommit>());

            finished &= await ArchiveAndDropAsync(deps, chunk, cancellationToken);
        }

        return finished;
    }

    // False only after a failure. A chunk that is kept needs a person or later rows, and no retry.
    private async Task<bool> ArchiveAndDropAsync(
        RetentionDependencies deps, AuditChunk chunk, CancellationToken cancellationToken)
    {
        // Spec 027. This sweep publishes from a background loop, where nothing
        // is in progress, so without a journey the announcement is an orphan and
        // nothing downstream can be traced back to the run that archived it.
        //
        // Inside the loop, which is the OPPOSITE placement to the stream-health
        // site — and the same rule. One journey per announcement: there an
        // iteration is usually no announcement, so the journey belongs in the
        // domain event handler; here an iteration is exactly one, so it belongs
        // here (FR-003).
        //
        // Worth stating because there is no domain event handler on this path.
        // Anyone arriving from spec 026 looks for one, does not find it, and
        // moves on — which is how this call site stayed an orphan while the
        // mechanism to fix it was already registered for this context.
        using var journey = journeys.Begin(OriginName);

        try
        {
            var archived = await deps.Archiver.ArchiveChunkAsync(chunk, cancellationToken);
            if (!archived.HasValue)
            {
                return true;
            }

            var result = archived.Value;
            var alreadyAnnounced = announcedChunks.TryGetValue(chunk.ChunkIdentifier, out var announcedMd5)
                && announcedMd5 == result.ContentMd5;
            if (!alreadyAnnounced)
            {
                await AnnounceAsync(deps, chunk, result, cancellationToken);
                announcedChunks[chunk.ChunkIdentifier] = result.ContentMd5;
            }

            if (!await deps.Inventory.DropChunkAsync(chunk, result.RowCount, cancellationToken))
            {
                return true;
            }

            announcedChunks.Remove(chunk.ChunkIdentifier);

            logger.ArchivedChunk(chunk.ChunkIdentifier, result.RowCount, result.AlreadyArchived, result.ArchiveObjectKey);
            return true;
        }
        catch (OperationCanceledException cancelled) when (cancellationToken.IsCancellationRequested)
        {
            // Only our own cancellation leaves the sweep; the journey is marked first
            // so an interrupted archive is not mistaken for a successful one.
            journey.Failed(cancelled);
            throw;
        }
        catch (Exception ex) when (cancellationToken.IsCancellationRequested || IsUnreachable(ex))
        {
            // Every other chunk would fail the same way, so the pass ends here and reports the cause once.
            journey.Failed(ex);
            throw;
        }
        catch (Exception ex)
        {
            journey.Failed(ex);
            logger.ArchiveChunkFailed(ex, chunk.ChunkIdentifier);
            return false;
        }
    }

    private async Task AnnounceAsync(
        RetentionDependencies deps,
        AuditChunk chunk,
        ChunkArchiveResult result,
        CancellationToken cancellationToken)
    {
        AuditChunkArchivedV1 @event = new(
            chunk.ChunkIdentifier,
            FabId: null,
            result.RowCount,
            chunk.OccurredFrom,
            chunk.OccurredUntil,
            clock.UtcNow,
            result.ArchiveObjectKey,
            result.ContentMd5,
            Metadata: new EventMetadata(Guid.CreateVersion7(), clock.UtcNow, null, null));
        await deps.Events.PublishAsync(@event, cancellationToken);

        // Nothing is written through EF here, so without this commit the announcement never leaves the outbox.
        await deps.Commit.CommitAsync(cancellationToken);
    }

    private static bool IsUnreachable(Exception exception) => exception switch
    {
        SocketException or AuditArchiveUnreachableException => true,
        AggregateException aggregate => aggregate.InnerExceptions.Any(IsUnreachable),
        { InnerException: { } inner } => IsUnreachable(inner),
        _ => false,
    };

    /// <summary>The per-sweep scoped collaborators (own a DbContext / outbox session).</summary>
    private sealed record RetentionDependencies(
        IAuditChunkInventory Inventory,
        IAuditChunkArchiver Archiver,
        IEventBus Events,
        ITransactionalCommit Commit);
}

/// <summary>
/// Configuration for <see cref="AuditRetentionHostedService"/>.
/// </summary>
public sealed class AuditRetentionOptions
{
    public const string SectionName = "AuditObservability:Retention";

    /// <summary>How old a chunk has to be before it's archived + dropped. Default 90 days (spec 009 FR-013).</summary>
    public TimeSpan RetentionWindow { get; set; } = TimeSpan.FromDays(90);

    /// <summary>How often the worker wakes up to sweep. Default daily.</summary>
    public TimeSpan TickInterval { get; set; } = TimeSpan.FromHours(24);
}
