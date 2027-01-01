using System.Security.Cryptography;
using Amazon.S3;
using Microsoft.Extensions.Logging;

namespace SmartSentinelEye.Shared.ArchiveStore.Tests;

public class S3UploadStreamTests
{
    private static readonly CancellationToken CancellationToken = TestContext.Current.CancellationToken;

    private readonly RecordingLogger logger = new();

    [Fact]
    public async Task Content_goes_up_in_parts_of_eight_mebibytes_and_a_smaller_last_one()
    {
        using RecordingS3 store = new();
        var content = RandomNumberGenerator.GetBytes((2 * S3UploadStream.PartBytes) + 5);

        await UploadAsync(store, content);

        store.Parts.Select(part => part.Length)
            .ShouldBe([S3UploadStream.PartBytes, S3UploadStream.PartBytes, 5]);
        store.Parts.SelectMany(part => part).ToArray().AsSpan().SequenceEqual(content).ShouldBeTrue();
        store.CompletedParts.ShouldBe([1, 2, 3]);
    }

    [Fact]
    public async Task Content_that_fills_its_last_part_sends_no_empty_one()
    {
        using RecordingS3 store = new();

        await UploadAsync(store, new byte[20], partBytes: 10);

        store.Parts.Select(part => part.Length).ShouldBe([10, 10]);
    }

    [Fact]
    public async Task Each_part_carries_its_own_md5()
    {
        using RecordingS3 store = new();

        await UploadAsync(store, RandomNumberGenerator.GetBytes(25), partBytes: 10);

        store.PartDigests.Count.ShouldBe(3);
        store.PartDigests.ShouldBe(store.Parts.Select(part => Convert.ToBase64String(Md5(part))));
    }

    [Fact]
    public async Task Completing_tells_the_etag_and_the_md5_of_the_whole_content()
    {
        using RecordingS3 store = new();
        var content = RandomNumberGenerator.GetBytes(25);

        var uploaded = await UploadAsync(store, content, partBytes: 10);

        uploaded.ETag.ShouldBe(RecordingS3.ETag);
        uploaded.Md5.ShouldBe(Md5(content));
        store.Aborted.ShouldBe(0);
    }

    [Fact]
    public async Task Without_completion_nothing_appears_and_the_upload_is_aborted()
    {
        using RecordingS3 store = new();

        await using (var upload = await S3UploadStream.StartAsync(store, "bucket", "key", logger, CancellationToken, partBytes: 10))
        {
            await upload.WriteAsync(new byte[25], CancellationToken);
        }

        store.Parts.Count.ShouldBe(2);
        store.Completed.ShouldBe(0);
        store.Aborted.ShouldBe(1);
    }

    [Fact]
    public async Task A_refused_part_fails_the_upload_and_aborts_it()
    {
        using RecordingS3 store = new() { RefusedPart = 2 };

        await Should.ThrowAsync<AmazonS3Exception>(() => UploadAsync(store, new byte[25], partBytes: 10));

        store.Completed.ShouldBe(0);
        store.Aborted.ShouldBe(1);
    }

    [Fact]
    public async Task After_a_refused_part_the_upload_takes_no_more_and_cannot_be_completed()
    {
        using RecordingS3 store = new() { RefusedPart = 1 };
        await using var upload = await S3UploadStream.StartAsync(store, "bucket", "key", logger, CancellationToken, partBytes: 10);
        await Should.ThrowAsync<AmazonS3Exception>(async () => await upload.WriteAsync(new byte[10], CancellationToken));

        // A compressing stream still flushes into this one while the failure is on its way out.
        await upload.WriteAsync(new byte[10], CancellationToken);

        store.Parts.ShouldBeEmpty();
        await Should.ThrowAsync<InvalidOperationException>(() => upload.CompleteAsync(default, CancellationToken));
        store.Completed.ShouldBe(0);
    }

    [Fact]
    public async Task A_complete_upload_takes_no_more_content_and_no_second_completion()
    {
        using RecordingS3 store = new();
        await using var upload = await S3UploadStream.StartAsync(store, "bucket", "key", logger, CancellationToken, partBytes: 10);
        await upload.WriteAsync(new byte[5], CancellationToken);
        await upload.CompleteAsync(default, CancellationToken);

        await Should.ThrowAsync<InvalidOperationException>(async () => await upload.WriteAsync(new byte[10], CancellationToken));
        await Should.ThrowAsync<InvalidOperationException>(() => upload.CompleteAsync(default, CancellationToken));
        store.Completed.ShouldBe(1);
    }

    [Fact]
    public async Task A_failed_abort_does_not_hide_the_failure_that_led_to_it()
    {
        using RecordingS3 store = new() { RefusedPart = 1, RefusesAbort = true };

        var failure = await Should.ThrowAsync<AmazonS3Exception>(() => UploadAsync(store, new byte[25], partBytes: 10));

        failure.Message.ShouldBe("BadDigest");
        store.Aborted.ShouldBe(1);
    }

    [Fact]
    public async Task A_connection_that_breaks_during_the_abort_does_not_hide_the_failure_that_led_to_it()
    {
        using RecordingS3 store = new() { RefusedPart = 1, ConnectionBreaksOnAbort = true };

        var failure = await Should.ThrowAsync<AmazonS3Exception>(() => UploadAsync(store, new byte[25], partBytes: 10));

        failure.Message.ShouldBe("BadDigest");
    }

    [Fact]
    public async Task A_failed_abort_is_logged_because_its_parts_stay_and_take_up_space()
    {
        using RecordingS3 store = new() { RefusedPart = 1, RefusesAbort = true };

        await Should.ThrowAsync<AmazonS3Exception>(() => UploadAsync(store, new byte[25], partBytes: 10));

        var logged = logger.Entries.ShouldHaveSingleItem();
        logged.Level.ShouldBe(LogLevel.Warning);
        logged.Message.ShouldContain("key");
    }

    [Fact]
    public async Task More_parts_than_the_store_takes_fail_with_the_limit()
    {
        using RecordingS3 store = new();

        var failure = await Should.ThrowAsync<InvalidOperationException>(
            () => UploadAsync(store, new byte[S3UploadStream.MaximumParts + 1], partBytes: 1));

        failure.Message.ShouldContain("10000");
        store.Parts.Count.ShouldBe(S3UploadStream.MaximumParts);
        store.Aborted.ShouldBe(1);
    }

    private async Task<UploadedContent> UploadAsync(
        RecordingS3 store,
        byte[] content,
        int partBytes = S3UploadStream.PartBytes)
    {
        await using var upload = await S3UploadStream.StartAsync(store, "bucket", "key", logger, CancellationToken, partBytes);
        await upload.WriteAsync(content, CancellationToken);
        return await upload.CompleteAsync(default, CancellationToken);
    }

#pragma warning disable CA5351 // The store checks parts by MD5.
    private static byte[] Md5(byte[] content) => MD5.HashData(content);
#pragma warning restore CA5351
}
