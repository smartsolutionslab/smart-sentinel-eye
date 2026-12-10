using System.Security.Cryptography;
using Azure.Storage;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Blobs.Specialized;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.AuditObservability.Infrastructure.Archive;

internal sealed class HashingBlockSink : Stream
{
    public const int BlockSizeBytes = 4 * 1024 * 1024;

    private const int BlockIdentifierBytes = 48;
    private const int BlockIdentifierPrefixBytes = 16;

#pragma warning disable CA5351, S4790 // Content-MD5 is an integrity check, not a security primitive.
    private readonly IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
#pragma warning restore CA5351, S4790
    private readonly BlockBlobClient? blob;
    private readonly byte[]? block;
    private readonly List<string> blockIdentifiers = [];
    private readonly byte[] blockIdentifierPrefix = new byte[BlockIdentifierPrefixBytes];
    private int buffered;
    private bool completed;
    private bool disposed;
    private bool faulted;

    private HashingBlockSink(BlockBlobClient? blob)
    {
        this.blob = blob;
        block = blob is null ? null : new byte[BlockSizeBytes];
        RandomNumberGenerator.Fill(blockIdentifierPrefix);
    }

    public IReadOnlyList<string> BlockIdentifiers => blockIdentifiers;

    public override bool CanRead => false;

    public override bool CanSeek => false;

    public override bool CanWrite => !disposed && !completed;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public static HashingBlockSink HashOnly() => new(null);

    public static HashingBlockSink StagingTo(BlockBlobClient blob)
    {
        Ensure.That(blob).IsNotNull();

        return new(blob);
    }

    public void Abandon() => faulted = true;

    public async Task<byte[]> CompleteAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (completed)
        {
            throw new InvalidOperationException("The sink is already completed.");
        }

        if (faulted)
        {
            throw new InvalidOperationException("The sink faulted or was abandoned; its hash is partial.");
        }

        if (buffered > 0)
        {
            await StageBufferedAsync(cancellationToken);
        }

        completed = true;
        return hash.GetHashAndReset();
    }

    public override async ValueTask WriteAsync(
        ReadOnlyMemory<byte> buffer,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (completed)
        {
            throw new NotSupportedException("The sink is completed and cannot be written to.");
        }

        if (faulted)
        {
            return;
        }

        hash.AppendData(buffer.Span);
        if (block is null)
        {
            return;
        }

        while (!buffer.IsEmpty)
        {
            var count = Math.Min(buffer.Length, BlockSizeBytes - buffered);
            buffer.Slice(0, count).CopyTo(block.AsMemory(buffered));
            buffered += count;
            buffer = buffer[count..];
            if (buffered == BlockSizeBytes)
            {
                await StageBufferedAsync(cancellationToken);
            }
        }
    }

    public override Task WriteAsync(
        byte[] buffer,
        int offset,
        int count,
        CancellationToken cancellationToken)
        => WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override void Flush()
    {
    }

    public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        disposed = true;
        if (disposing)
        {
            hash.Dispose();
        }

        base.Dispose(disposing);
    }

    private async Task StageBufferedAsync(CancellationToken cancellationToken)
    {
        var identifier = BuildBlockIdentifier(blockIdentifiers.Count);
        using MemoryStream content = new(block!, 0, buffered, writable: false);
        BlockBlobStageBlockOptions options = new()
        {
            TransferValidation = new UploadTransferValidationOptions
            {
                ChecksumAlgorithm = StorageChecksumAlgorithm.MD5,
            },
        };

        try
        {
            await blob!.StageBlockAsync(identifier, content, options, cancellationToken);
        }
        catch
        {
            faulted = true;
            throw;
        }

        blockIdentifiers.Add(identifier);
        buffered = 0;
    }

    private string BuildBlockIdentifier(int index)
    {
        var raw = new byte[BlockIdentifierBytes];
        blockIdentifierPrefix.CopyTo(raw, 0);
        BitConverter.TryWriteBytes(raw.AsSpan(BlockIdentifierPrefixBytes), (long)index);
        return Convert.ToBase64String(raw);
    }
}
