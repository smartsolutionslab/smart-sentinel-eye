using System.Globalization;
using System.Reflection;
using JasperFx.CodeGeneration.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Moq;
using SmartSentinelEye.Identity.Application.Commands;
using SmartSentinelEye.Identity.Application.Commands.Handlers;
using SmartSentinelEye.Identity.Application.EventHandlers;
using SmartSentinelEye.Identity.Application.KeycloakAdmin;
using SmartSentinelEye.Identity.Domain.RegisteredClient;
using SmartSentinelEye.Shared.Contracts;
using SmartSentinelEye.Shared.Contracts.EventIngestion;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;
using Wolverine;
using Wolverine.ErrorHandling;
using Wolverine.Runtime;
using Wolverine.Runtime.Handlers;
using RegisteredClientAggregate = SmartSentinelEye.Identity.Domain.RegisteredClient.RegisteredClient;

namespace SmartSentinelEye.Identity.Infrastructure.Tests.WebhookIntegrations;

/// <summary>ADR-0215: disabling a webhook client is retried when another writer saved the same row first.</summary>
public class WebhookClientDisableLostRaceTests
{
    private const string IntegrationName = "press-1";
    private const string WebhookClientId = $"webhook-{IntegrationName}";

    private static readonly FabIdentifier Munich = FabIdentifier.From("munich");

    private static readonly DateTimeOffset Moment =
        DateTimeOffset.Parse("2026-08-24T11:00:00Z", CultureInfo.InvariantCulture);

    public static TheoryData<object> DisablingMessages => [Revocation(), RaceDisable()];

    [Theory]
    [MemberData(nameof(DisablingMessages))]
    public async Task A_lost_race_is_retried_after_100_ms_500_ms_and_2_s_then_dead_lettered(object message)
    {
        var graph = await DiscoverAsync();

        DelayOf(ContinuationFor(graph, message, new DbUpdateConcurrencyException(), 1)).ShouldBe(TimeSpan.FromMilliseconds(100));
        DelayOf(ContinuationFor(graph, message, new DbUpdateConcurrencyException(), 2)).ShouldBe(TimeSpan.FromMilliseconds(500));
        DelayOf(ContinuationFor(graph, message, new DbUpdateConcurrencyException(), 3)).ShouldBe(TimeSpan.FromSeconds(2));
        ContinuationFor(graph, message, new DbUpdateConcurrencyException(), 4).GetType().Name.ShouldBe("MoveToErrorQueue");
    }

    [Theory]
    [MemberData(nameof(DisablingMessages))]
    public async Task Any_other_failed_save_is_dead_lettered_on_the_first_attempt(object message)
    {
        var graph = await DiscoverAsync();

        ContinuationFor(graph, message, new DbUpdateException(), 1).GetType().Name.ShouldBe("MoveToErrorQueue");
    }

    [Theory]
    [MemberData(nameof(DisablingMessages))]
    public async Task A_disable_that_loses_to_a_secret_roll_loads_the_row_again_and_disables_it(object message)
    {
        Attempts attempts = new(ClientLeftByTheWinner: Client());

        await HandleAsync(message, attempts);

        attempts.Repositories.ShouldBe(2);
        attempts.ClientLeftByTheWinner.ShouldNotBeNull().DisabledAt.ShouldNotBeNull();
        attempts.KeycloakDisables.ShouldBe(2);
    }

    [Theory]
    [MemberData(nameof(DisablingMessages))]
    public async Task A_disable_that_loses_to_another_disable_finds_nothing_left_to_do(object message)
    {
        Attempts attempts = new(ClientLeftByTheWinner: null);

        await HandleAsync(message, attempts);

        attempts.Repositories.ShouldBe(2);
        attempts.KeycloakDisables.ShouldBe(1);
    }

    private static WebhookIntegrationRevokedV1 Revocation() =>
        new(IntegrationName, Moment, new EventMetadata(Guid.CreateVersion7(), Moment, Munich.Value, null));

    private static WebhookClientRaceDisableFailed RaceDisable() => new(IntegrationName, Munich.Value);

    private static RegisteredClientAggregate Client() =>
        RegisteredClientAggregate.Register(
            ClientId.From(WebhookClientId),
            ClientKind.WebhookIntegration,
            Munich,
            OperatorIdentifier.From(Guid.CreateVersion7()),
            Clock());

    private static IClock Clock() => Mock.Of<IClock>(clock => clock.UtcNow == Moment);

    private static async Task HandleAsync(object message, Attempts attempts)
    {
        using var host = BuildHost(services => services
            .AddSingleton(Clock())
            .AddScoped(_ => attempts.NextRepository())
            .AddSingleton(attempts.Keycloak())
            .AddScoped<
                ICommandHandler<DisableWebhookClientCommand, Result<RegisteredClientIdentifier, DisableWebhookClientError>>,
                DisableWebhookClientCommandHandler>());
        await host.StartAsync();

        await host.Services.GetRequiredService<IMessageBus>().InvokeAsync(message);
    }

    private static IHost BuildHost(Action<IServiceCollection>? configureServices = null)
    {
        var builder = Host.CreateApplicationBuilder();
        configureServices?.Invoke(builder.Services);
        builder.UseWolverine(options =>
        {
            options.Discovery.IncludeAssembly(typeof(WebhookIntegrationRevokedIntegrationEventHandler).Assembly);
            IdentityInfrastructureModule.ConfigureMessageHandling(options);
            options.ServiceLocationPolicy = ServiceLocationPolicy.AllowedButWarn;
            options.StubAllExternalTransports();
        });

        return builder.Build();
    }

    private static async Task<HandlerGraph> DiscoverAsync()
    {
        using var host = BuildHost();
        await host.StartAsync();
        var graph = host.Services.GetRequiredService<HandlerGraph>();
        await host.StopAsync();
        return graph;
    }

    private static IContinuation ContinuationFor(HandlerGraph graph, object message, Exception exception, int attempt)
    {
        var chain = graph.ChainFor(message.GetType());
        chain.ShouldNotBeNull();
        var rules = (FailureRuleCollection)Internal("CombineRules").Invoke(chain.Failures, [graph.Failures])!;
        Envelope envelope = new() { Attempts = attempt };
        return (IContinuation)Internal("DetermineExecutionContinuation").Invoke(rules, [exception, envelope])!;
    }

    private static MethodInfo Internal(string name) =>
        typeof(FailureRuleCollection).GetMethod(
            name,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
        ?? throw new InvalidOperationException($"Wolverine no longer has FailureRuleCollection.{name}.");

    private static TimeSpan DelayOf(IContinuation continuation)
    {
        continuation.GetType().Name.ShouldBe("RetryInlineContinuation");
        var delay = continuation.GetType().GetProperty(
                "Delay",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("RetryInlineContinuation no longer exposes Delay.");
        return (TimeSpan)delay.GetValue(continuation)!;
    }

    private sealed record Attempts(RegisteredClientAggregate? ClientLeftByTheWinner)
    {
        public int Repositories { get; private set; }

        public int KeycloakDisables { get; private set; }

        public IRegisteredClientRepository NextRepository()
        {
            var losesTheRace = ++Repositories == 1;
            var found = losesTheRace ? Client() : ClientLeftByTheWinner;

            Mock<IRegisteredClientRepository> repository = new();
            repository
                .Setup(clients => clients.GetWithinFabAsync(Munich, ClientId.From(WebhookClientId), It.IsAny<CancellationToken>()))
                .ReturnsAsync(found is null
                    ? Option<RegisteredClientAggregate>.None
                    : Option<RegisteredClientAggregate>.Some(found));
            repository
                .Setup(clients => clients.SaveAsync(It.IsAny<CancellationToken>()))
                .Returns(losesTheRace
                    ? Task.FromException(new DbUpdateConcurrencyException("the other writer saved first"))
                    : Task.CompletedTask);
            return repository.Object;
        }

        public IKeycloakAdminClient Keycloak()
        {
            Mock<IKeycloakAdminClient> keycloak = new();
            keycloak
                .Setup(admin => admin.DisableClientAsync(WebhookClientId, It.IsAny<CancellationToken>()))
                .Callback(() => KeycloakDisables++)
                .Returns(Task.CompletedTask);
            return keycloak.Object;
        }
    }
}
