using System.Net;
using System.Net.Sockets;
using Azure.Storage.Blobs;
using SmartSentinelEye.EventIngestion.Application.Retention;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.EventIngestion.Infrastructure.Retention;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Tests.Retention;

public class BlobEventDayArchiveUnreachableTests
{
    // Port 1 refuses at once, and one attempt is enough to see it.
    private static readonly BlobServiceClient Unreachable = new(
        new Uri("http://127.0.0.1:1/account"),
        new BlobClientOptions { Retry = { MaxRetries = 0 } });

    private static readonly EventDay Day = new(FabIdentifier.From("munich"), new DateOnly(2026, 5, 17));

    [Fact]
    public async Task Asking_a_store_that_does_not_answer_says_so() =>
        await Should.ThrowAsync<EventArchiveUnreachableException>(
            () => new BlobEventDayArchive(Unreachable).RecordedCountAsync(Day, TestContext.Current.CancellationToken));

    [Fact]
    public async Task Asking_a_store_that_accepts_the_connection_and_stays_silent_says_so()
    {
        using TcpListener silent = new(IPAddress.Loopback, 0);
        silent.Start();
        BlobServiceClient client = new(
            new Uri($"http://{silent.LocalEndpoint}/account"),
            new BlobClientOptions
            {
                Retry = { MaxRetries = 1, Delay = TimeSpan.Zero, NetworkTimeout = TimeSpan.FromMilliseconds(200) },
            });

        await Should.ThrowAsync<EventArchiveUnreachableException>(
            () => new BlobEventDayArchive(client).RecordedCountAsync(Day, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Stopping_the_service_is_not_an_unreachable_store()
    {
        using CancellationTokenSource stopped = new();
        await stopped.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(
            () => new BlobEventDayArchive(Unreachable).RecordedCountAsync(Day, stopped.Token));
    }

    [Fact]
    public async Task Writing_to_a_store_that_does_not_answer_says_so()
    {
        ArchivedEvent[] events =
        [
            new(Guid.CreateVersion7(), "munich", "plc", "station-4", "Alarm", Day.Start, Day.Start, "{}", 0),
        ];

        await Should.ThrowAsync<EventArchiveUnreachableException>(
            () => new BlobEventDayArchive(Unreachable)
                .WriteAsync(Day, events.ToAsyncEnumerable(), TestContext.Current.CancellationToken));
    }
}
