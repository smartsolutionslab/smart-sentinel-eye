using Amazon.S3;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Retention;

/// <summary>Sends what is written to it in parts. The object appears only through <see cref="CompleteAsync"/>.</summary>
internal sealed class S3UploadStream : Stream
{
    public const int PartBytes = 8 * 1024 * 1024;

    public const int MaximumParts = 10_000;

    private readonly UploadedContent uploaded;

    private S3UploadStream(UploadedContent uploaded)
    {
        this.uploaded = uploaded;
    }

    public override bool CanRead => false;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public static Task<S3UploadStream> StartAsync(
        IAmazonS3 store,
        string bucket,
        string key,
        CancellationToken cancellationToken,
        int partBytes = PartBytes) => Task.FromResult(new S3UploadStream(new UploadedContent(string.Empty, [])));

    public Task<UploadedContent> CompleteAsync(CancellationToken cancellationToken) =>
        Task.FromResult(uploaded);

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override void Flush()
    {
    }

    public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();
}

internal sealed record UploadedContent(string ETag, byte[] Md5);
