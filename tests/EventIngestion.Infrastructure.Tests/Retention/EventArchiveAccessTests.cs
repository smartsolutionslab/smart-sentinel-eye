using System.Net;
using System.Net.Sockets;
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using SmartSentinelEye.EventIngestion.Infrastructure.Retention;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Tests.Retention;

public class EventArchiveAccessTests
{
    private const string Secret = "do-not-show-this";

    [Theory]
    [InlineData("AccessKey=events;SecretKey=do-not-show-this", "Endpoint")]
    [InlineData("Endpoint=https://store.fab;SecretKey=do-not-show-this", "AccessKey")]
    [InlineData("Endpoint=https://store.fab;AccessKey=events", "SecretKey")]
    [InlineData("Endpoint=https://store.fab;AccessKey=events;SecretKey=", "SecretKey")]
    [InlineData("Endpoint=store.fab;AccessKey=events;SecretKey=do-not-show-this", "Endpoint")]
    [InlineData("Endpoint=ftp://store.fab;AccessKey=events;SecretKey=do-not-show-this", "Endpoint")]
    public void A_missing_or_wrong_part_is_named_without_the_secret(string connectionString, string part)
    {
        var failure = Should.Throw<InvalidOperationException>(() => EventArchiveAccess.CreateClient(connectionString));

        failure.Message.ShouldContain("event-archive");
        failure.Message.ShouldContain(part);
        failure.ToString().ShouldNotContain(Secret);
    }

    [Fact]
    public void Several_missing_parts_are_named_at_once()
    {
        var failure = Should.Throw<InvalidOperationException>(
            () => EventArchiveAccess.CreateClient("Endpoint=https://store.fab"));

        failure.Message.ShouldContain("AccessKey");
        failure.Message.ShouldContain("SecretKey");
        failure.Message.ShouldNotContain("Endpoint");
    }

    [Fact]
    public void Text_that_is_no_connection_string_is_refused_without_being_shown()
    {
        var failure = Should.Throw<InvalidOperationException>(() => EventArchiveAccess.CreateClient(Secret));

        failure.Message.ShouldContain("event-archive");
        failure.ToString().ShouldNotContain(Secret);
    }

    [Fact]
    public void A_silent_store_is_given_up_after_two_minutes_and_two_more_tries()
    {
        using var client = EventArchiveAccess.CreateClient("Endpoint=https://store.fab;AccessKey=events;SecretKey=secret");

        client.Config.Timeout.ShouldBe(TimeSpan.FromMinutes(2));
        client.Config.MaxErrorRetry.ShouldBe(2);
    }

    [Fact]
    public async Task Requests_go_to_the_configured_address_with_the_configured_key()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        using var client = EventArchiveAccess.CreateClient(
            $"Endpoint=http://{listener.LocalEndpoint};AccessKey=events;SecretKey=secret");

        var asked = client.GetObjectMetadataAsync(
            new GetObjectMetadataRequest { BucketName = "event-archive", Key = "a/day" },
            TestContext.Current.CancellationToken);
        var request = await AnswerNotFoundAsync(listener).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        await Should.ThrowAsync<AmazonS3Exception>(() => asked);
        request.ShouldStartWith("HEAD /event-archive/a/day ");
        request.ShouldContain("Credential=events/");
        request.ShouldContain("/us-east-1/s3/aws4_request");
    }

    private static async Task<string> AnswerNotFoundAsync(TcpListener listener)
    {
        using var connection = await listener.AcceptTcpClientAsync(TestContext.Current.CancellationToken);
        await using var stream = connection.GetStream();
        StringBuilder request = new();
        var buffer = new byte[4096];
        while (!request.ToString().Contains("\r\n\r\n", StringComparison.Ordinal))
        {
            var count = await stream.ReadAsync(buffer, TestContext.Current.CancellationToken);
            request.Append(Encoding.ASCII.GetString(buffer, 0, count));
        }

        await stream.WriteAsync(
            "HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray(),
            TestContext.Current.CancellationToken);
        return request.ToString();
    }
}
