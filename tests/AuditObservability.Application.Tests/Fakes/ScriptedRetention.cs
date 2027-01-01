using Microsoft.Extensions.DependencyInjection;
using SmartSentinelEye.AuditObservability.Application.Retention;
using SmartSentinelEye.Shared.Contracts.AuditObservability;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.AuditObservability.Application.Tests.Fakes;

public enum RetentionOperation
{
    List,
    Archive,
    Publish,
    Commit,
    Drop,
}

/// <summary>One call into a retention collaborator: which operation, for which chunk, its count so far, in which scope.</summary>
public sealed record RetentionCall(RetentionOperation Operation, Guid? ChunkIdentifier, int Attempt, int Scope);

/// <summary>
/// The worker's four scoped collaborators over one thread-safe state, with a script that can fail or block
/// any call. Publish stages per scope and commit releases, as the outbox does, so a test sees which
/// announcements actually left and in which scope each step completed.
/// </summary>
public sealed class ScriptedRetention(IEnumerable<AuditChunk> seed)
{
    private readonly Lock gate = new();
    private readonly List<AuditChunk> chunks = [.. seed];
    private readonly HashSet<Guid> archived = [];
    private readonly List<RetentionCall> completed = [];
    private readonly List<Guid> dropped = [];
    private readonly List<Guid> released = [];
    private readonly Dictionary<RetentionOperation, int> attempts = [];
    private int scopesOpened;
    private int scopesDisposed;
    private int busResolutions;

    public Func<RetentionCall, CancellationToken, Task> Script { get; init; } = (_, _) => Task.CompletedTask;

    /// <summary>Given the 1-based count of bus resolutions, the exception resolving it throws, if any.</summary>
    public Func<int, Exception?> BusResolutionFailure { get; init; } = _ => null;

    public IReadOnlyList<RetentionCall> Completed
    {
        get
        {
            lock (gate)
            {
                return [.. completed];
            }
        }
    }

    public IReadOnlyList<Guid> Dropped
    {
        get
        {
            lock (gate)
            {
                return [.. dropped];
            }
        }
    }

    public int ScopesOpened => Volatile.Read(ref scopesOpened);

    public int ScopesDisposed => Volatile.Read(ref scopesDisposed);

    public int Attempts(RetentionOperation operation)
    {
        lock (gate)
        {
            return attempts.GetValueOrDefault(operation);
        }
    }

    public SingleHolderLock RetentionLock { get; } = new();

    public int ReleasedFor(Guid chunkIdentifier)
    {
        lock (gate)
        {
            return released.Count(identifier => identifier == chunkIdentifier);
        }
    }

    public IServiceCollection Register(IServiceCollection services) =>
        services
            .AddScoped(_ => new RetentionScope(this, Interlocked.Increment(ref scopesOpened)))
            .AddSingleton<IAuditRetentionLock>(RetentionLock)
            .AddScoped<IAuditChunkInventory>(provider => new Inventory(this, provider.GetRequiredService<RetentionScope>()))
            .AddScoped<IAuditChunkArchiver>(provider => new Archiver(this, provider.GetRequiredService<RetentionScope>()))
            .AddScoped(provider => new Outbox(this, provider.GetRequiredService<RetentionScope>()))
            .AddScoped<IEventBus>(ResolveBus)
            .AddScoped<ITransactionalCommit>(provider => provider.GetRequiredService<Outbox>());

    private Outbox ResolveBus(IServiceProvider provider)
    {
        var failure = BusResolutionFailure(Interlocked.Increment(ref busResolutions));
        if (failure is not null)
        {
            throw failure;
        }

        return provider.GetRequiredService<Outbox>();
    }

    private async Task EnterAsync(
        RetentionOperation operation,
        Guid? chunkIdentifier,
        RetentionScope scope,
        CancellationToken cancellationToken)
    {
        int attempt;
        lock (gate)
        {
            attempt = attempts.GetValueOrDefault(operation) + 1;
            attempts[operation] = attempt;
        }

        await Script(new RetentionCall(operation, chunkIdentifier, attempt, scope.Number), cancellationToken);
    }

    private void Complete(RetentionOperation operation, Guid? chunkIdentifier, RetentionScope scope)
    {
        lock (gate)
        {
            completed.Add(new RetentionCall(operation, chunkIdentifier, attempts[operation], scope.Number));
        }
    }

    private sealed class RetentionScope(ScriptedRetention owner, int number) : IDisposable
    {
        public int Number => number;

        public void Dispose() => Interlocked.Increment(ref owner.scopesDisposed);
    }

    private sealed class Inventory(ScriptedRetention owner, RetentionScope scope) : IAuditChunkInventory
    {
        public async Task<IReadOnlyList<AuditChunk>> ListChunksOlderThanAsync(
            DateTimeOffset boundary,
            CancellationToken cancellationToken)
        {
            await owner.EnterAsync(RetentionOperation.List, null, scope, cancellationToken);

            lock (owner.gate)
            {
                return [.. owner.chunks.Where(chunk => chunk.OccurredUntil <= boundary)];
            }
        }

        public async Task<bool> DropChunkAsync(AuditChunk chunk, int archivedRowCount, CancellationToken cancellationToken)
        {
            await owner.EnterAsync(RetentionOperation.Drop, chunk.ChunkIdentifier, scope, cancellationToken);

            lock (owner.gate)
            {
                owner.chunks.RemoveAll(candidate => candidate.ChunkIdentifier == chunk.ChunkIdentifier);
                owner.dropped.Add(chunk.ChunkIdentifier);
            }

            owner.Complete(RetentionOperation.Drop, chunk.ChunkIdentifier, scope);
            return true;
        }
    }

    private sealed class Archiver(ScriptedRetention owner, RetentionScope scope) : IAuditChunkArchiver
    {
        public async Task<Option<ChunkArchiveResult>> ArchiveChunkAsync(
            AuditChunk chunk,
            CancellationToken cancellationToken)
        {
            await owner.EnterAsync(RetentionOperation.Archive, chunk.ChunkIdentifier, scope, cancellationToken);

            bool alreadyArchived;
            lock (owner.gate)
            {
                alreadyArchived = !owner.archived.Add(chunk.ChunkIdentifier);
            }

            owner.Complete(RetentionOperation.Archive, chunk.ChunkIdentifier, scope);
            return Option<ChunkArchiveResult>.Some(
                new ChunkArchiveResult($"chunk-{chunk.ChunkIdentifier:N}", "md5", 42, alreadyArchived));
        }
    }

    private sealed class Outbox(ScriptedRetention owner, RetentionScope scope) : IEventBus, ITransactionalCommit
    {
        private readonly List<Guid> staged = [];

        public async Task PublishAsync<TEvent>(TEvent integrationEvent, CancellationToken cancellationToken = default)
            where TEvent : notnull
        {
            var chunkIdentifier = (integrationEvent as AuditChunkArchivedV1)?.ChunkIdentifier;
            await owner.EnterAsync(RetentionOperation.Publish, chunkIdentifier, scope, cancellationToken);

            if (chunkIdentifier is { } announced)
            {
                staged.Add(announced);
            }

            owner.Complete(RetentionOperation.Publish, chunkIdentifier, scope);
        }

        public async Task CommitAsync(CancellationToken cancellationToken)
        {
            Guid? chunkIdentifier = staged.Count > 0 ? staged[0] : null;
            await owner.EnterAsync(RetentionOperation.Commit, chunkIdentifier, scope, cancellationToken);

            lock (owner.gate)
            {
                owner.released.AddRange(staged);
            }

            staged.Clear();
            owner.Complete(RetentionOperation.Commit, chunkIdentifier, scope);
        }
    }
}
