using System.Collections.Concurrent;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Wolverine;
using Wolverine.Runtime;
using Wolverine.Transports.Local;
using Wolverine.Transports.Sending;

namespace SmartSentinelEye.Automation.Infrastructure.Tests.Messaging;

/// <summary>
/// Sends through Wolverine's own inline agent, configured as Automation composes it. Only the
/// broker is replaced, by a sender that refuses on demand.
/// </summary>
public sealed class RuleEffectSendOrderTests
{
    private const string EarlierRule = "earlier rule";
    private const string LaterRule = "later rule";

    [Fact]
    public async Task A_failed_send_is_repeated_before_the_next_rules_effect_goes_out()
    {
        using var host = ComposeAutomation();
        RefusingSender broker = new(refusals: 1);
        using var agent = CreateAgent(host, broker);

        await agent.EnqueueOutgoingAsync(new Envelope(EarlierRule));
        await agent.EnqueueOutgoingAsync(new Envelope(LaterRule));

        await broker.WaitForDeliveriesAsync(2);
        broker.Delivered.ShouldBe([EarlierRule, LaterRule]);
    }

    [Fact]
    public async Task An_effect_the_broker_keeps_refusing_fails_the_event_instead_of_vanishing()
    {
        using var host = ComposeAutomation();
        RefusingSender broker = new(refusals: int.MaxValue);
        using var agent = CreateAgent(host, broker);

        await Should.ThrowAsync<IOException>(async () => await agent.EnqueueOutgoingAsync(new Envelope(EarlierRule)));
    }

    // Built, never started: starting would need Postgres and RabbitMQ.
    private static IHost ComposeAutomation()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                [$"ConnectionStrings:{AutomationPersistenceModule.DatabaseConnectionName}"] =
                    "Host=127.0.0.1;Database=unused;Username=unused;Password=unused",
                ["ConnectionStrings:rabbitmq"] = "amqp://guest:guest@127.0.0.1:5672",
            });
        builder.AddAutomationInfrastructure();
        return builder.Build();
    }

    private static InlineSendingAgent CreateAgent(IHost host, ISender broker)
    {
        var runtime = host.Services.GetRequiredService<IWolverineRuntime>();
        return new InlineSendingAgent(
            NullLogger.Instance,
            broker,
            new LocalQueue("probe"),
            runtime.MessageTracking,
            runtime.Options.Durability);
    }

    private sealed class RefusingSender(int refusals) : ISender
    {
        private readonly ConcurrentQueue<string> delivered = new();
        private int attempts;

        public string[] Delivered => [.. delivered];

        public bool SupportsNativeScheduledSend => false;

        public Uri Destination { get; } = new("local://probe");

        public Task<bool> PingAsync() => Task.FromResult(true);

        public ValueTask SendAsync(Envelope envelope)
        {
            if (Interlocked.Increment(ref attempts) <= refusals)
            {
                throw new IOException("The channel is closed.");
            }

            delivered.Enqueue((string)envelope.Message!);
            return ValueTask.CompletedTask;
        }

        public async Task WaitForDeliveriesAsync(int count)
        {
            using CancellationTokenSource deadline = new(TimeSpan.FromSeconds(10));
            while (delivered.Count < count)
            {
                await Task.Delay(10, deadline.Token);
            }
        }
    }
}
