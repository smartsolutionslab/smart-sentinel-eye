using System.Data.Common;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SmartSentinelEye.EventIngestion.Application.Ingress;
using SmartSentinelEye.EventIngestion.Domain.DeadLetter;
using SmartSentinelEye.EventIngestion.Domain.Event;
using SmartSentinelEye.EventIngestion.Infrastructure.Ingress;
using SmartSentinelEye.EventIngestion.Infrastructure.Tests.Fakes;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Tests;

/// <summary>
/// The real subscriber and the real MQTTnet client against a broker hand-written on the loopback, because the
/// hazard is on the wire: which connection a PUBACK goes out on, and whether it goes out before DISCONNECT.
/// </summary>
public class MqttSubscriberAcknowledgementTests
{
    private const byte Puback = 0x40;

    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(5);

    // The connection loop waits about a second before it reconnects.
    private static readonly TimeSpan Reconnect = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task A_retry_pending_when_the_connection_drops_never_acknowledges_on_the_next_connection()
    {
        TaskCompletionSource landing = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var harness = new Harness(
            _ => landing.Task.IsCompleted ? Task.CompletedTask : Task.FromException(new TransientDatabaseException()));
        await harness.Subscriber.StartAsync(CancellationToken.None);
        var first = await harness.Broker.AcceptAsync(sessionPresent: false).WaitAsync(Deadline);
        await first.Subscribed.WaitAsync(Deadline);
        await first.PublishAsync(7, "fab/hamburg/plc/dev-1", "{not json"u8.ToArray());
        await WaitForAsync(() => harness.Ledger.Attempts >= 2, Deadline);

        first.Close();
        var second = await harness.Broker.AcceptAsync(sessionPresent: true).WaitAsync(Reconnect);
        await second.Subscribed.WaitAsync(Reconnect);
        landing.SetResult();

        var acknowledged = await ObservedAsync(() => second.Packets(Puback).Count > 0, TimeSpan.FromMilliseconds(500));
        acknowledged.ShouldBeFalse(
            "a PUBACK for packet 7 went out on a connection that never delivered it; "
            + $"a real broker releases whatever that connection's packet 7 is. Connection 2 received: {Describe(second)}");
        first.Packets(Puback).ShouldBeEmpty($"connection 1 received: {Describe(first)}");
    }

    [Fact]
    public async Task A_first_write_that_lands_while_stopping_is_acknowledged_before_the_client_disconnects()
    {
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var harness = new Harness(
            attempt => attempt == 1 ? HoldAsync(entered, release.Task) : Task.CompletedTask);
        await harness.Subscriber.StartAsync(CancellationToken.None);
        var connection = await harness.Broker.AcceptAsync(sessionPresent: false).WaitAsync(Deadline);
        await connection.Subscribed.WaitAsync(Deadline);
        await connection.PublishAsync(9, "fab/hamburg/plc/dev-2", "{not json"u8.ToArray());
        await entered.Task.WaitAsync(Deadline);

        var stopping = harness.Subscriber.StopAsync(CancellationToken.None);
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(200));
        }
        finally
        {
            release.TrySetResult();
        }

        await stopping.WaitAsync(Deadline);
        await connection.Ended.WaitAsync(Deadline);

        // MQTTnet closes with a reset, which can take an unread DISCONNECT with it, so the order is read off the PUBACK
        // arriving at all: one sent after the close never reaches the broker.
        var because = "a dead letter written while stopping was not acknowledged before the client disconnected, "
            + "so the broker keeps the delivery and it is recorded again on the next connection. "
            + $"Connection 1 received: {Describe(connection)}";
        connection.Packets(Puback).Select(packet => packet.Identifier).ShouldBe([(ushort?)9], because);
    }

    [Fact]
    public async Task An_event_stored_after_a_reconnect_is_not_acknowledged_on_the_next_connection()
    {
        var channel = new HoldingChannel();
        await using var harness = new Harness(_ => Task.CompletedTask, channel);
        await harness.Subscriber.StartAsync(CancellationToken.None);
        var first = await harness.Broker.AcceptAsync(sessionPresent: false).WaitAsync(Deadline);
        await first.Subscribed.WaitAsync(Deadline);
        await first.PublishAsync(7, "fab/hamburg/plc/dev-1", WellFormedEvent());
        var delivery = await channel.Written.WaitAsync(Deadline);

        first.Close();
        var second = await harness.Broker.AcceptAsync(sessionPresent: true).WaitAsync(Reconnect);
        await second.Subscribed.WaitAsync(Reconnect);
        await delivery.Completion.StoredAsync(CancellationToken.None);

        var acknowledged = await ObservedAsync(() => second.Packets(Puback).Count > 0, TimeSpan.FromMilliseconds(500));
        acknowledged.ShouldBeFalse(
            "packet 7 of the new connection may be another event, which the broker would drop before it is stored. "
            + $"Connection 2 received: {Describe(second)}");
    }

    [Fact]
    public async Task An_event_stored_on_its_own_connection_is_acknowledged()
    {
        var channel = new HoldingChannel();
        await using var harness = new Harness(_ => Task.CompletedTask, channel);
        await harness.Subscriber.StartAsync(CancellationToken.None);
        var connection = await harness.Broker.AcceptAsync(sessionPresent: false).WaitAsync(Deadline);
        await connection.Subscribed.WaitAsync(Deadline);
        await connection.PublishAsync(7, "fab/hamburg/plc/dev-1", WellFormedEvent());
        var delivery = await channel.Written.WaitAsync(Deadline);

        await delivery.Completion.StoredAsync(CancellationToken.None);

        await WaitForAsync(() => connection.Packets(Puback).Count > 0, Deadline);
        connection.Packets(Puback).Select(packet => packet.Identifier).ShouldBe([(ushort?)7]);
    }

    [Fact]
    public async Task A_payload_that_is_not_UTF8_is_dead_lettered_and_acknowledged()
    {
        await using var harness = new Harness(_ => Task.CompletedTask);
        await harness.Subscriber.StartAsync(CancellationToken.None);
        var connection = await harness.Broker.AcceptAsync(sessionPresent: false).WaitAsync(Deadline);
        await connection.Subscribed.WaitAsync(Deadline);

        await connection.PublishAsync(7, "fab/hamburg/plc/dev-1", Latin1Event());

        await WaitForAsync(() => connection.Packets(Puback).Count > 0, Deadline);
        connection.Packets(Puback).Select(packet => packet.Identifier).ShouldBe([(ushort?)7]);
        harness.Ledger.Attempts.ShouldBe(1, "the delivery is recorded as a dead letter");
    }

    [Fact]
    public async Task A_delivery_that_arrives_while_stopping_is_left_with_the_broker()
    {
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        // The background retry is held, not the first attempt, so stopping waits while deliveries still arrive.
        await using var harness = new Harness(attempt => attempt switch
        {
            1 => Task.FromException(new TransientDatabaseException()),
            2 => HoldAsync(entered, release.Task),
            _ => Task.CompletedTask,
        });
        await harness.Subscriber.StartAsync(CancellationToken.None);
        var connection = await harness.Broker.AcceptAsync(sessionPresent: false).WaitAsync(Deadline);
        await connection.Subscribed.WaitAsync(Deadline);
        await connection.PublishAsync(9, "fab/hamburg/plc/dev-2", "{not json"u8.ToArray());
        await entered.Task.WaitAsync(Deadline);

        var stopping = harness.Subscriber.StopAsync(CancellationToken.None);
        bool acknowledged;
        try
        {
            await connection.PublishAsync(10, "fab/hamburg/plc/dev-2", WellFormedEvent());
            acknowledged = await ObservedAsync(
                () => connection.Packets(Puback).Exists(packet => packet.Identifier == 10),
                TimeSpan.FromMilliseconds(500));
        }
        finally
        {
            release.TrySetResult();
        }

        await stopping.WaitAsync(Deadline);
        acknowledged.ShouldBeFalse(
            "a delivery nobody stored was acknowledged while stopping, so the broker discarded the only copy. "
            + $"Connection 1 received: {Describe(connection)}");
    }

    [Fact]
    public async Task Stopping_does_not_wait_for_a_full_channel()
    {
        var channel = new FullChannel();
        await using var harness = new Harness(_ => Task.CompletedTask, channel);
        await harness.Subscriber.StartAsync(CancellationToken.None);
        var connection = await harness.Broker.AcceptAsync(sessionPresent: false).WaitAsync(Deadline);
        await connection.Subscribed.WaitAsync(Deadline);
        await connection.PublishAsync(11, "fab/hamburg/plc/dev-1", WellFormedEvent());
        await channel.Entered.WaitAsync(Deadline);

        try
        {
            await harness.Subscriber.StopAsync(CancellationToken.None).WaitAsync(Deadline);
        }
        finally
        {
            channel.MakeRoom();
        }

        await connection.Ended.WaitAsync(Deadline);
        connection.Packets(Puback).ShouldBeEmpty("the event never reached the channel, so the broker must keep it");
    }

    private static byte[] WellFormedEvent() => Encoding.UTF8.GetBytes(
        $$$"""{"eventId":"{{{Guid.CreateVersion7()}}}","kind":"DoorOpened","occurredAt":"2026-12-01T10:00:00Z","payload":{"a":1}}""");

    private static byte[] Latin1Event() => Encoding.Latin1.GetBytes(
        $$$"""{"eventId":"{{{Guid.CreateVersion7()}}}","kind":"DoorOpened","occurredAt":"2026-12-01T10:00:00Z","payload":{"name":"Tür"}}""");

    private static string Describe(BrokerConnection connection)
    {
        var packets = connection.Received.Select(
            packet => $"0x{packet.First:x2}" + (packet.Identifier is { } identifier ? $" (id {identifier})" : string.Empty));

        return string.Join(", ", packets) is { Length: > 0 } described ? described : "nothing";
    }

    private static async Task HoldAsync(TaskCompletionSource entered, Task release)
    {
        entered.TrySetResult();
        await release;
    }

    private static async Task WaitForAsync(Func<bool> condition, TimeSpan timeout)
    {
        (await ObservedAsync(condition, timeout)).ShouldBeTrue("the condition was not reached before the deadline");
    }

    private static async Task<bool> ObservedAsync(Func<bool> condition, TimeSpan timeout)
    {
        var elapsed = Stopwatch.StartNew();
        while (!condition())
        {
            if (elapsed.Elapsed >= timeout)
            {
                return false;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(10));
        }

        return true;
    }

    private sealed class Harness : IAsyncDisposable
    {
        private readonly HttpClient http = new(new StubKeycloak());
        private readonly MqttTokenProvider tokens;
        private readonly ServiceProvider provider;

        public Harness(Func<int, Task> onSave, IIngestChannel? channel = null)
        {
            Ledger.OnSave = onSave;
            Broker = new LoopbackBroker();
            provider = new ServiceCollection()
                .AddScoped<IDeadLetterRepository>(_ => Ledger.Open())
                .BuildServiceProvider();
            var mosquitto = Options.Create(new MosquittoOptions
            {
                Host = IPAddress.Loopback.ToString(),
                Port = Broker.Port,
                KeycloakUrl = "https://keycloak.test",
                ClientSecret = "a-secret",
            });
            tokens = new MqttTokenProvider(
                new StubHttpClientFactory(http),
                mosquitto,
                TimeProvider.System,
                NullLogger<MqttTokenProvider>.Instance);
            var retry = Options.Create(new IngestRetryOptions
            {
                InitialBackoff = TimeSpan.FromMilliseconds(5),
                MaximumBackoff = TimeSpan.FromMilliseconds(20),
                MaximumRetryWindow = TimeSpan.FromMinutes(1),
            });
            Subscriber = new MqttSubscriberHostedService(
                new MosquittoConnectionFactory(mosquitto, tokens, NullLogger<MosquittoConnectionFactory>.Instance),
                channel ?? new RejectingChannel(),
                provider.GetRequiredService<IServiceScopeFactory>(),
                new SystemClock(),
                mosquitto,
                retry,
                new IngestProgress(TimeProvider.System),
                new RecordingLogger<MqttSubscriberHostedService>());
        }

        public LoopbackBroker Broker { get; }

        public Ledger Ledger { get; } = new();

        public MqttSubscriberHostedService Subscriber { get; }

        public async ValueTask DisposeAsync()
        {
            await Subscriber.StopAsync(CancellationToken.None).WaitAsync(Deadline);
            Subscriber.Dispose();
            await provider.DisposeAsync();
            tokens.Dispose();
            http.Dispose();
            await Broker.DisposeAsync();
        }
    }

    private sealed class HoldingChannel : IIngestChannel
    {
        private readonly TaskCompletionSource<IngestDelivery> written =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<IngestDelivery> Written => written.Task;

        public int CurrentDepth => 0;

        public ValueTask WriteAsync(IngestDelivery delivery, CancellationToken cancellationToken)
        {
            written.TrySetResult(delivery);
            return ValueTask.CompletedTask;
        }

        public Task<IReadOnlyList<IngestDelivery>> ReadBatchAsync(int maximum, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public IReadOnlyList<IngestDelivery> TakeAvailable(int maximum) => throw new NotSupportedException();

        public Task<bool> WaitForArrivalAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FullChannel : IIngestChannel
    {
        private readonly TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource room = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Entered => entered.Task;

        public int CurrentDepth => 0;

        public void MakeRoom() => room.TrySetResult();

        public async ValueTask WriteAsync(IngestDelivery delivery, CancellationToken cancellationToken)
        {
            entered.TrySetResult();
            await room.Task.WaitAsync(cancellationToken);
        }

        public Task<IReadOnlyList<IngestDelivery>> ReadBatchAsync(int maximum, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public IReadOnlyList<IngestDelivery> TakeAvailable(int maximum) => throw new NotSupportedException();

        public Task<bool> WaitForArrivalAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    /// <summary>Every well-formed delivery would be a different test; none is sent.</summary>
    private sealed class RejectingChannel : IIngestChannel
    {
        public int CurrentDepth => 0;

        public ValueTask WriteAsync(IngestDelivery delivery, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("no well-formed delivery is sent in these tests");

        public Task<IReadOnlyList<IngestDelivery>> ReadBatchAsync(int maximum, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public IReadOnlyList<IngestDelivery> TakeAvailable(int maximum) => throw new NotSupportedException();

        public Task<bool> WaitForArrivalAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    /// <summary>A broker of the few MQTT 3.1.1 packets the subscriber exchanges, on an ephemeral loopback port.</summary>
    private sealed class LoopbackBroker : IAsyncDisposable
    {
        private readonly TcpListener listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource stopping = new();
        private readonly List<BrokerConnection> connections = [];

        public LoopbackBroker()
        {
            listener.Start();
        }

        public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;

        public async Task<BrokerConnection> AcceptAsync(bool sessionPresent)
        {
            var client = await listener.AcceptTcpClientAsync(stopping.Token);
            BrokerConnection connection = new(client, sessionPresent, stopping.Token);
            lock (connections)
            {
                connections.Add(connection);
            }

            return connection;
        }

        public async ValueTask DisposeAsync()
        {
            await stopping.CancelAsync();
            listener.Stop();
            lock (connections)
            {
                connections.ForEach(connection => connection.Close());
            }

            stopping.Dispose();
        }
    }

    private sealed class BrokerConnection
    {
        private readonly TcpClient client;
        private readonly List<Packet> received = [];
        private readonly TaskCompletionSource subscribed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource ended = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public BrokerConnection(TcpClient client, bool sessionPresent, CancellationToken cancellationToken)
        {
            this.client = client;
            _ = RunAsync(sessionPresent, cancellationToken);
        }

        public Task Subscribed => subscribed.Task;

        public Task Ended => ended.Task;

        public List<Packet> Received
        {
            get
            {
                lock (received)
                {
                    return [.. received];
                }
            }
        }

        public List<Packet> Packets(byte first) => [.. Received.Where(packet => packet.First == first)];

        public async Task PublishAsync(ushort packetIdentifier, string topic, byte[] body)
        {
            var topicBytes = Encoding.UTF8.GetBytes(topic);
            var remaining = 2 + topicBytes.Length + 2 + body.Length;
            List<byte> packet = [0x32];
            do
            {
                var digit = remaining % 128;
                remaining /= 128;
                packet.Add((byte)(remaining > 0 ? digit | 128 : digit));
            }
            while (remaining > 0);

            packet.AddRange([(byte)(topicBytes.Length >> 8), (byte)(topicBytes.Length & 0xFF)]);
            packet.AddRange(topicBytes);
            packet.AddRange([(byte)(packetIdentifier >> 8), (byte)(packetIdentifier & 0xFF)]);
            packet.AddRange(body);

            await client.GetStream().WriteAsync(packet.ToArray());
        }

        public void Close() => client.Close();

        private static async Task<Packet?> ReadPacketAsync(Stream stream, CancellationToken cancellationToken)
        {
            var one = new byte[1];
            if (await stream.ReadAsync(one, cancellationToken) == 0)
            {
                return null;
            }

            var first = one[0];
            var multiplier = 1;
            var length = 0;
            byte digit;
            do
            {
                await stream.ReadExactlyAsync(one, cancellationToken);
                digit = one[0];
                length += (digit & 127) * multiplier;
                multiplier *= 128;
            }
            while ((digit & 128) != 0);

            var rest = new byte[length];
            await stream.ReadExactlyAsync(rest, cancellationToken);

            return new Packet(first, rest);
        }

        private async Task RunAsync(bool sessionPresent, CancellationToken cancellationToken)
        {
            try
            {
                var stream = client.GetStream();

                await ReadPacketAsync(stream, cancellationToken);
                await stream.WriteAsync(new byte[] { 0x20, 0x02, (byte)(sessionPresent ? 1 : 0), 0x00 }, cancellationToken);

                while (await ReadPacketAsync(stream, cancellationToken) is { } packet)
                {
                    if (packet.First == 0x82)
                    {
                        await stream.WriteAsync(new byte[] { 0x90, 0x03, packet.Body[0], packet.Body[1], 0x01 }, cancellationToken);
                        subscribed.TrySetResult();
                        continue;
                    }

                    lock (received)
                    {
                        received.Add(packet);
                    }
                }
            }
            catch (Exception exception) when (
                exception is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
            {
                // The peer or the test closed the socket; the end of the stream is the observation.
                _ = exception;
            }
            finally
            {
                ended.TrySetResult();
            }
        }
    }

    private sealed class Packet(byte first, byte[] body)
    {
        public byte First => first;

        public byte[] Body => body;

        public ushort? Identifier => first == Puback && body.Length >= 2 ? (ushort)((body[0] << 8) | body[1]) : null;
    }

    private sealed class Ledger
    {
        private int attempts;

        public Func<int, Task> OnSave { get; set; } = _ => Task.CompletedTask;

        public int Attempts => Volatile.Read(ref attempts);

        public IDeadLetterRepository Open() => new UnitOfWork(this);

        private sealed class UnitOfWork(Ledger ledger) : IDeadLetterRepository
        {
            public void Add(DeadLetter deadLetter)
            {
            }

            public async Task SaveAsync(CancellationToken cancellationToken)
            {
                cancellationToken.ThrowIfCancellationRequested();

                await ledger.OnSave(Interlocked.Increment(ref ledger.attempts));
            }

            public Task<IReadOnlySet<(FabIdentifier Fab, EventIdentifier Identifier)>> ExistingAsync(
                IReadOnlyCollection<(FabIdentifier Fab, EventIdentifier Identifier)> candidates,
                CancellationToken cancellationToken) =>
                Task.FromResult<IReadOnlySet<(FabIdentifier Fab, EventIdentifier Identifier)>>(
                    new HashSet<(FabIdentifier Fab, EventIdentifier Identifier)>());

            public Task<int> PromoteHeldAsync(FabIdentifier fab, Kind kind, CancellationToken cancellationToken) =>
                throw new NotSupportedException();
        }
    }

    private sealed class StubHttpClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class StubKeycloak : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"access_token":"a-token","expires_in":300,"token_type":"Bearer"}""",
                    Encoding.UTF8,
                    "application/json"),
            });
    }

    private sealed class TransientDatabaseException() : DbException("the database is unreachable");
}
