using SmartSentinelEye.AuditObservability.Infrastructure.Archive;
using Shouldly;

namespace SmartSentinelEye.Architecture.Tests.Persistence;

public class HashingBlockSinkTests
{
    [Fact]
    public async Task A_completed_sink_reports_it_cannot_write_and_rejects_a_write()
    {
        await using var sink = HashingBlockSink.HashOnly();
        await sink.WriteAsync(new byte[] { 1 }, default);
        await sink.CompleteAsync(default);

        sink.CanWrite.ShouldBeFalse();
        await Should.ThrowAsync<NotSupportedException>(async () => await sink.WriteAsync(new byte[] { 2 }, default));
    }

    [Fact]
    public async Task A_disposed_sink_reports_it_cannot_write_and_rejects_a_write()
    {
        var sink = HashingBlockSink.HashOnly();
        await sink.DisposeAsync();

        sink.CanWrite.ShouldBeFalse();
        await Should.ThrowAsync<ObjectDisposedException>(async () => await sink.WriteAsync(new byte[] { 1 }, default));
    }

    [Fact]
    public async Task Completing_a_second_time_throws_instead_of_returning_an_empty_input_hash()
    {
        await using var sink = HashingBlockSink.HashOnly();
        await sink.WriteAsync(new byte[] { 1 }, default);
        await sink.CompleteAsync(default);

        await Should.ThrowAsync<InvalidOperationException>(async () => await sink.CompleteAsync(default));
    }

    [Fact]
    public async Task Completing_after_a_faulted_stage_throws_instead_of_returning_a_partial_hash()
    {
        var blob = new FakeBlockBlobClient(new FakeBlobState(new Calls()) { StageFailsWith = new Azure.RequestFailedException(500, "storage unavailable") });
        await using var sink = HashingBlockSink.StagingTo(blob);
        await Should.ThrowAsync<Azure.RequestFailedException>(
            async () => await sink.WriteAsync(new byte[HashingBlockSink.BlockSizeBytes], default));

        await Should.ThrowAsync<InvalidOperationException>(async () => await sink.CompleteAsync(default));
    }

    [Fact]
    public async Task Completing_after_dispose_throws_object_disposed()
    {
        FakeBlobState state = new(new Calls());
        var sink = HashingBlockSink.StagingTo(new FakeBlockBlobClient(state));
        await sink.WriteAsync(new byte[] { 1 }, default);
        await sink.DisposeAsync();

        await Should.ThrowAsync<ObjectDisposedException>(async () => await sink.CompleteAsync(default));
        state.StageTokens.ShouldBeEmpty();
    }
}
