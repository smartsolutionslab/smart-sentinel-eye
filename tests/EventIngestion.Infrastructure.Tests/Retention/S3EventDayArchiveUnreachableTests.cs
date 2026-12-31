using System.Net;
using System.Net.Sockets;
using System.Text;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using SmartSentinelEye.EventIngestion.Application.Retention;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.EventIngestion.Infrastructure.Retention;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Tests.Retention;

public sealed class S3EventDayArchiveUnreachableTests : IDisposable
{
    private static readonly EventDay Day = new(FabIdentifier.From("munich"), new DateOnly(2026, 5, 17));

    // Port 1 refuses at once, and one attempt is enough to see it.
    private readonly AmazonS3Client unreachable = Client("http://127.0.0.1:1");

    public void Dispose() => unreachable.Dispose();

    [Fact]
    public async Task Asking_a_store_that_does_not_answer_says_so() =>
        await Should.ThrowAsync<EventArchiveUnreachableException>(
            () => new S3EventDayArchive(unreachable).RecordedCountAsync(Day, TestContext.Current.CancellationToken));

    [Fact]
    public async Task Asking_a_store_that_accepts_the_connection_and_stays_silent_says_so()
    {
        using TcpListener silent = new(IPAddress.Loopback, 0);
        silent.Start();
        using var client = Client($"http://{silent.LocalEndpoint}", TimeSpan.FromMilliseconds(200));

        await Should.ThrowAsync<EventArchiveUnreachableException>(
            () => new S3EventDayArchive(client).RecordedCountAsync(Day, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_store_that_falls_silent_while_content_is_read_back_says_so()
    {
        using FallsSilent client = new();
        S3EventDayArchive archive = new(client) { ReadPatience = TimeSpan.FromMilliseconds(200) };

        await Should.ThrowAsync<EventArchiveUnreachableException>(
            () => archive.RecordedCountAsync(Day, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Stopping_the_service_is_not_an_unreachable_store()
    {
        using CancellationTokenSource stopped = new();
        await stopped.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(
            () => new S3EventDayArchive(unreachable).RecordedCountAsync(Day, stopped.Token));
    }

    [Fact]
    public async Task Writing_to_a_store_that_does_not_answer_says_so()
    {
        ArchivedEvent[] events =
        [
            new(Guid.CreateVersion7(), "munich", "plc", "station-4", "Alarm", Day.Start, Day.Start, "{}", 0),
        ];

        await Should.ThrowAsync<EventArchiveUnreachableException>(
            () => new S3EventDayArchive(unreachable)
                .WriteAsync(Day, events.ToAsyncEnumerable(), TestContext.Current.CancellationToken));
    }

    private static AmazonS3Client Client(string address, TimeSpan? timeout = null) => new(
        new BasicAWSCredentials("access", "secret"),
        new AmazonS3Config
        {
            ServiceURL = address,
            MaxErrorRetry = 0,
            Timeout = timeout ?? TimeSpan.FromSeconds(10),
        });

    /// <summary>Has a record, content with another ETag, and never sends that content.</summary>
    private sealed class FallsSilent() : AmazonS3Client(
        new BasicAWSCredentials("access", "secret"),
        new AmazonS3Config { ServiceURL = "http://127.0.0.1:1" })
    {
        public override Task<GetObjectMetadataResponse> GetObjectMetadataAsync(
            GetObjectMetadataRequest request,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new GetObjectMetadataResponse { ETag = "\"now\"" });

        public override Task<GetObjectResponse> GetObjectAsync(
            GetObjectRequest request,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new GetObjectResponse
            {
                ETag = "\"now\"",
                ResponseStream = request.Key.EndsWith(".complete.json", StringComparison.Ordinal)
                    ? new MemoryStream(Encoding.UTF8.GetBytes("""{"events":1,"md5":"AAAAAAAAAAAAAAAAAAAAAA==","etag":"\"then\""}"""))
                    : new SilentStream(),
            });
    }

    private sealed class SilentStream : MemoryStream
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }
    }
}
