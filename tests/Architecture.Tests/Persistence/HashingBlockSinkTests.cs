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
}
