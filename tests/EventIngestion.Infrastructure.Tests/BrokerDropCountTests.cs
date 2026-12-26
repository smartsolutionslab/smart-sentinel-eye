using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MQTTnet;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using SmartSentinelEye.EventIngestion.Application.Ingress;
using SmartSentinelEye.EventIngestion.Infrastructure.Ingress;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Tests;

public class BrokerDropCountTests
{
    [Fact]
    public async Task The_brokers_own_total_is_exported()
    {
        using var host = BuildHost(out var exporter);
        await DeliverAsync(host, "42");
        await DeliverAsync(host, "45");

        Flush(host);

        exporter.Totals.ShouldBe([45]);
    }

    [Fact]
    public async Task A_restarted_broker_starts_again_at_its_own_number()
    {
        using var host = BuildHost(out var exporter);
        await DeliverAsync(host, "42");
        await DeliverAsync(host, "0");

        Flush(host);

        exporter.Totals.ShouldBe([0]);
    }

    [Fact]
    public void Nothing_is_exported_before_the_broker_was_heard()
    {
        using var host = BuildHost(out var exporter);
        host.Services.GetRequiredService<BrokerDropCount>();

        Flush(host);

        exporter.Totals.ShouldBeEmpty("a zero would claim that nothing was dropped");
    }

    [Theory]
    [InlineData("")]
    [InlineData("-1")]
    [InlineData("many")]
    [InlineData("99999999999999999999999")]
    public async Task A_value_that_is_not_a_count_is_ignored(string value)
    {
        using var host = BuildHost(out var exporter);
        await DeliverAsync(host, "42");
        await DeliverAsync(host, value);

        Flush(host);

        exporter.Totals.ShouldBe([42]);
    }

    [Fact]
    public async Task The_counter_connection_leaves_the_subscribers_session_alone()
    {
        using var host = BuildHost(out _);
        MosquittoOptions subscriber = new() { Host = "mosquitto.test", Port = 1883 };
        var counter = subscriber.ForBrokerCounter(BrokerDropCountHostedService.DroppedTopic);
        using CancellationTokenSource soon = new(TimeSpan.FromSeconds(10));

        var connection = await host.Services.GetRequiredService<MosquittoConnectionFactory>()
            .CreateAsync(counter, persistentSession: false, soon.Token);

        connection.Options.ClientId.ShouldNotBe(subscriber.ClientId);
        connection.Options.CleanSession.ShouldBeTrue("nothing reads a queue kept for a counter");
        counter.Username.ShouldBe(subscriber.Username);
        counter.SubscribeTopic.ShouldBe("$SYS/broker/publish/messages/dropped");
    }

    private static Task DeliverAsync(IHost host, string value)
    {
        var service = host.Services.GetServices<IHostedService>().OfType<BrokerDropCountHostedService>().Single();
        var message = new MqttApplicationMessageBuilder()
            .WithTopic(BrokerDropCountHostedService.DroppedTopic)
            .WithPayload(Encoding.UTF8.GetBytes(value))
            .Build();
        return service.OnMessageReceived(new MqttApplicationMessageReceivedEventArgs(
            "event-ingestion-broker-counter",
            message,
            new MQTTnet.Packets.MqttPublishPacket(),
            acknowledgeHandler: null));
    }

    private static void Flush(IHost host) => host.Services.GetRequiredService<MeterProvider>().ForceFlush();

    private static IHost BuildHost(out CapturingExporter exporter)
    {
        CapturingExporter captured = new();
        var builder = Host.CreateEmptyApplicationBuilder(null);
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:event-ingestion-db"] = "Host=localhost;Database=x;Username=u;Password=p",
            ["ConnectionStrings:rabbitmq"] = "amqp://guest:guest@localhost:5672",
            ["ConnectionStrings:messaging"] = "amqp://guest:guest@localhost:5672",
            ["ConnectionStrings:keycloak"] = "http://localhost:1",
            ["Mosquitto:Endpoint"] = "localhost:1883",
        });
        builder.Logging.ClearProviders();
        builder.AddEventIngestionInfrastructure();
        builder.Services.AddOpenTelemetry()
            .WithMetrics(metrics => metrics.AddReader(new BaseExportingMetricReader(captured)));
        exporter = captured;
        return builder.Build();
    }

    private sealed class CapturingExporter : BaseExporter<Metric>
    {
        public List<long> Totals { get; } = [];

        public override ExportResult Export(in Batch<Metric> batch)
        {
            foreach (var metric in batch)
            {
                if (metric.Name != BrokerDropCount.MetricName)
                {
                    continue;
                }

                foreach (ref readonly var point in metric.GetMetricPoints())
                {
                    Totals.Add(point.GetSumLong());
                }
            }

            return ExportResult.Success;
        }
    }
}
