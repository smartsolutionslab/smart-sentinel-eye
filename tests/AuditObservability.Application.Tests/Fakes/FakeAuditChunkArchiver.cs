using SmartSentinelEye.AuditObservability.Application.Retention;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.AuditObservability.Application.Tests.Fakes;

public sealed class FakeAuditChunkArchiver : IAuditChunkArchiver
{
    private readonly Dictionary<Guid, ChunkArchiveResult> store = [];
    private readonly HashSet<Guid> grown = [];

    public List<AuditChunk> ArchivedChunks { get; } = [];
    public Exception? FailNextCall { get; set; }
    public HashSet<Guid> HoldsMore { get; } = [];

    public Task<Option<ChunkArchiveResult>> ArchiveChunkAsync(
        AuditChunk chunk, CancellationToken cancellationToken)
    {
        if (FailNextCall is not null)
        {
            var toThrow = FailNextCall;
            FailNextCall = null;
            throw toThrow;
        }

        if (HoldsMore.Contains(chunk.ChunkIdentifier))
        {
            return Task.FromResult(Option<ChunkArchiveResult>.None);
        }

        if (grown.Remove(chunk.ChunkIdentifier))
        {
            var previous = store[chunk.ChunkIdentifier];
            store[chunk.ChunkIdentifier] = previous with
            {
                RowCount = previous.RowCount + 1,
                ContentMd5 = $"{previous.ContentMd5}+",
            };
            ArchivedChunks.Add(chunk);
            return Task.FromResult(Option<ChunkArchiveResult>.Some(store[chunk.ChunkIdentifier]));
        }

        if (store.TryGetValue(chunk.ChunkIdentifier, out var cached))
        {
            ArchivedChunks.Add(chunk);
            return Task.FromResult(Option<ChunkArchiveResult>.Some(cached with { AlreadyArchived = true }));
        }

        ChunkArchiveResult fresh = new(
            ArchiveObjectKey: $"fab=_unscoped/chunk-{chunk.ChunkIdentifier:N}.ndjson.gz",
            ContentMd5: $"md5-{chunk.ChunkIdentifier:N}"[..16],
            RowCount: 42,
            AlreadyArchived: false);
        store[chunk.ChunkIdentifier] = fresh;
        ArchivedChunks.Add(chunk);
        return Task.FromResult(Option<ChunkArchiveResult>.Some(fresh));
    }

    /// <summary>A row lands in an already archived chunk, so its next archive has new content.</summary>
    public void AddLateRow(AuditChunk chunk) => grown.Add(chunk.ChunkIdentifier);
}

public sealed class FakeAuditChunkInventory : IAuditChunkInventory
{
    private readonly List<AuditChunk> chunks;

    public FakeAuditChunkInventory(IEnumerable<AuditChunk> seed) => chunks = [.. seed];

    private int listingAttempts;

    public List<AuditChunk> Dropped { get; } = [];
    public int ListingAttempts => Volatile.Read(ref listingAttempts);
    public Exception? FailNextListing { get; set; }
    public bool BlockListingUntilCancelled { get; set; }
    public List<int> ArchivedRowCounts { get; } = [];
    public Guid? KeepOnce { get; set; }

    public async Task<IReadOnlyList<AuditChunk>> ListChunksOlderThanAsync(
        DateTimeOffset boundary, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref listingAttempts);

        if (BlockListingUntilCancelled)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }

        if (FailNextListing is not null)
        {
            var toThrow = FailNextListing;
            FailNextListing = null;
            await Task.Yield();
            throw toThrow;
        }

        IReadOnlyList<AuditChunk> stale = chunks
            .Where(c => c.OccurredUntil <= boundary)
            .ToList();
        return stale;
    }

    public Task<bool> DropChunkAsync(AuditChunk chunk, int archivedRowCount, CancellationToken cancellationToken)
    {
        ArchivedRowCounts.Add(archivedRowCount);
        if (KeepOnce == chunk.ChunkIdentifier)
        {
            KeepOnce = null;
            return Task.FromResult(false);
        }

        Dropped.Add(chunk);
        chunks.RemoveAll(c => c.ChunkIdentifier == chunk.ChunkIdentifier);
        return Task.FromResult(true);
    }
}
