using System.Globalization;
using System.Text;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MQTTnet;
using SmartSentinelEye.EventIngestion.Application.Ingress;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.EventIngestion.Infrastructure.Ingress;

/// <summary>
/// Listens to the broker's own drop counter. It has its own connection because the subscriber's is blocked, or its
/// queue full, exactly when drops happen.
/// </summary>
public sealed class BrokerDropCountHostedService(
    MosquittoConnectionFactory connectionFactory,
    IOptions<MosquittoOptions> options,
    BrokerDropCount drops,
    ILogger<BrokerDropCountHostedService> logger) : BackgroundService
{
    public const string DroppedTopic = "$SYS/broker/publish/messages/dropped";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var broker = options.Value.ForBrokerCounter(DroppedTopic);
        var connection = await connectionFactory.CreateAsync(broker, persistentSession: false, stoppingToken);

        using var client = connection.Client;
        client.ApplicationMessageReceivedAsync += OnMessageReceived;

        await new MqttConnectionLoop(
                connection, new MqttBackoff(), TimeProvider.System, broker, listeningChanged: _ => { }, logger)
            .RunAsync(stoppingToken);

        await client.TryDisconnectAsync(MqttClientDisconnectOptionsReason.NormalDisconnection, "shutting down");
    }

    internal Task OnMessageReceived(MqttApplicationMessageReceivedEventArgs args)
    {
        Ensure.That(args).IsNotNull();

        var text = Encoding.UTF8.GetString(args.ApplicationMessage.Payload);
        if (long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var total))
        {
            drops.Report(total);
            logger.BrokerDropCountRead(total);
        }
        else
        {
            logger.BrokerDropCountUnreadable(args.ApplicationMessage.Topic);
        }

        return Task.CompletedTask;
    }
}
