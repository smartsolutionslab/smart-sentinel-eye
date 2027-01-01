using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using SmartSentinelEye.Identity.Application.Commands;
using SmartSentinelEye.Identity.Application.EventHandlers;
using SmartSentinelEye.Identity.Domain.RegisteredClient;
using SmartSentinelEye.Shared.Contracts;
using SmartSentinelEye.Shared.Contracts.EventIngestion;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;
using Wolverine;
using Wolverine.ErrorHandling;
using Wolverine.Runtime;
using Wolverine.Runtime.Handlers;

namespace SmartSentinelEye.Identity.Infrastructure.Tests.WebhookIntegrations;

/// <summary>
/// Spec 328 (#2629). Proves — by actually running Wolverine's handler discovery
/// against the real <c>Identity.Application</c> assembly, not by reading source
/// text — that <see cref="WebhookIntegrationRevokedFailurePolicy"/> gives
/// <see cref="WebhookIntegrationRevokedV1"/>'s own handler chain, and (#2789) the chain of
/// <see cref="WebhookClientRaceDisableFailed"/>, a retry-with-
/// cooldown ladder (1 min, 2 min, then 5 min x 12 — 14 scheduled retries, 15
/// attempts in all) for exactly <see cref="WebhookClientDisableFailedException"/>,
/// that attempt 15 dead-letters, that the rule does not widen to a plain
/// <see cref="InvalidOperationException"/> or other failures, that the real
/// handler's own throw site is the exception the rule matches, and that no
/// other discovered chain, besides those two, gained a failure rule of its own. Mirrors
/// <c>WallSceneSwitchFailurePolicyTests</c> (spec 296) — same discovery
/// technique, same reflection-based read of an internal continuation's
/// <c>Delay</c>.
///
/// <para>
/// <b>How this runs without a live Postgres or RabbitMQ</b> (ADR-0103):
/// <see cref="WolverineOptions.StubAllExternalTransports"/>, plus never calling
/// <c>PersistMessagesWithPostgresql</c>, lets <c>UseWolverine</c> compile real
/// handler chains in-process. Discovery is driven off the real
/// <c>Identity.Application</c> assembly and
/// <see cref="IdentityInfrastructureModule.ConfigureMessageHandling"/> itself —
/// not a direct <c>Policies.Add&lt;...&gt;()</c> call — so this test also
/// covers the exact registration production uses (plan.md §4/§5.1).
/// </para>
///
/// <para>
/// <b>Counterfactuals (plan.md §5.2, run once the policy is implemented, then
/// reverted — not run by this file):</b> swapping <c>ScheduleRetry</c> for
/// <c>RetryWithCooldown</c> turns the ladder fact red on the continuation's type
/// name; widening any one 5-minute step to 10 minutes turns it red on that
/// attempt's delay; removing the <c>Policies.Add</c> call from
/// <c>ConfigureMessageHandling</c> turns all four red facts below red again;
/// reverting the handler to throw a bare <c>InvalidOperationException</c> turns
/// the link fact (and <c>Identity.Application.Tests</c>' own fact) red again.
/// </para>
/// </summary>
public class WebhookIntegrationRevokedFailurePolicyTests
{
    private static async Task<HandlerGraph> DiscoverAsync()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.UseWolverine(opts =>
        {
            opts.Discovery.IncludeAssembly(typeof(WebhookIntegrationRevokedIntegrationEventHandler).Assembly);
            IdentityInfrastructureModule.ConfigureMessageHandling(opts);
            opts.StubAllExternalTransports();
        });

        using var host = builder.Build();
        await host.StartAsync();
        var graph = host.Services.GetRequiredService<HandlerGraph>();
        await host.StopAsync();
        return graph;
    }

    private static FailureRule DisableFailureRuleOf(HandlerChain chain) =>
        chain.Failures
            .Where(rule => rule.Match.Matches(new WebhookClientDisableFailedException("w", "KEYCLOAK_UNAVAILABLE")))
            .ShouldHaveSingleItem();

    /// <summary>
    /// Reads the internal <c>ScheduledRetryContinuation</c>'s public <c>Delay</c>
    /// property by reflection — the type itself is internal to Wolverine, and
    /// reading <c>Delay</c> directly is culture-free unlike parsing
    /// <c>ToString()</c> (plan.md §5.1, mirroring the <c>MoveToErrorQueue</c>
    /// type-name technique <c>WallSceneSwitchFailurePolicyTests</c> already uses).
    /// </summary>
    private static TimeSpan ReadDelay(IContinuation continuation)
    {
        var property = continuation.GetType().GetProperty("Delay", BindingFlags.Public | BindingFlags.Instance);
        property.ShouldNotBeNull($"{continuation.GetType().Name} is expected to expose a public Delay property");
        var value = property.GetValue(continuation);
        return value.ShouldBeOfType<TimeSpan>();
    }

    [Fact]
    public async Task A_failed_disable_is_retried_after_one_minute_then_two_then_five_minutes_until_attempt_fourteen()
    {
        var graph = await DiscoverAsync();
        var chain = graph.ChainFor<WebhookIntegrationRevokedV1>();
        chain.ShouldNotBeNull();

        var rule = DisableFailureRuleOf(chain);

        List<TimeSpan> expectedLadder =
        [
            TimeSpan.FromMinutes(1),
            TimeSpan.FromMinutes(2),
            .. Enumerable.Repeat(TimeSpan.FromMinutes(5), 12),
        ];
        expectedLadder.Count.ShouldBe(14);

        for (var attempt = 1; attempt <= 14; attempt++)
        {
            Envelope envelope = new(SampleMessage()) { Attempts = attempt };
            var created = rule.TryCreateContinuation(
                new WebhookClientDisableFailedException("w", "KEYCLOAK_UNAVAILABLE"), envelope, out var continuation);

            created.ShouldBeTrue($"attempt {attempt} should still be on the retry ladder");
            continuation.ShouldNotBeNull();
            continuation.GetType().Name.ShouldBe(
                "ScheduledRetryContinuation",
                $"attempt {attempt} should schedule a retry rather than dead-letter or retry inline");
            ReadDelay(continuation).ShouldBe(
                expectedLadder[attempt - 1],
                $"attempt {attempt}'s cooldown should match the 1m, 2m, 5m x12 ladder");
        }
    }

    private static IEnumerable<string> InnerContinuationTypeNames(object composite)
    {
        var inner = composite.GetType().GetProperty("Inner", BindingFlags.Public | BindingFlags.Instance);
        inner.ShouldNotBeNull("CompositeContinuation exposes its inner continuations");
        return ((System.Collections.IEnumerable)inner.GetValue(composite)!)
            .Cast<object>()
            .Select(continuation => continuation.GetType().Name);
    }

    [Fact]
    public async Task The_fifteenth_failed_attempt_is_dead_lettered()
    {
        var graph = await DiscoverAsync();
        var chain = graph.ChainFor<WebhookIntegrationRevokedV1>();
        chain.ShouldNotBeNull();

        var rule = DisableFailureRuleOf(chain);

        Envelope envelope = new(SampleMessage()) { Attempts = 15 };
        var created = rule.TryCreateContinuation(
            new WebhookClientDisableFailedException("w", "KEYCLOAK_UNAVAILABLE"), envelope, out var continuation);

        created.ShouldBeTrue();
        continuation.ShouldNotBeNull();
        continuation.GetType().Name.ShouldBe(
            "CompositeContinuation",
            "the 15th attempt is past the 14-slot ladder and must dead-letter, not retry again");
        InnerContinuationTypeNames(continuation).ShouldContain(
            "MoveToErrorQueue",
            "the composite must still hold the dead-letter move, not only the signal");
    }

    [Fact]
    public async Task The_rule_matches_the_disable_failure_and_nothing_wider()
    {
        var graph = await DiscoverAsync();
        var chain = graph.ChainFor<WebhookIntegrationRevokedV1>();
        chain.ShouldNotBeNull();

        var rule = DisableFailureRuleOf(chain);

        rule.Match.Matches(new WebhookClientDisableFailedException("w", "KEYCLOAK_UNAVAILABLE")).ShouldBeTrue();
        rule.Match.Matches(new InvalidOperationException()).ShouldBeFalse(
            "scoped to WebhookClientDisableFailedException specifically, not every InvalidOperationException it derives from");
        rule.Match.Matches(new DbUpdateException()).ShouldBeFalse();
        rule.Match.Matches(new OperationCanceledException()).ShouldBeFalse();
    }

    [Fact]
    public async Task The_exception_the_handler_throws_on_KeycloakUnavailable_is_the_one_the_rule_matches()
    {
        var graph = await DiscoverAsync();
        var chain = graph.ChainFor<WebhookIntegrationRevokedV1>();
        chain.ShouldNotBeNull();

        var rule = DisableFailureRuleOf(chain);

        StubDisableWebhookClientCommandHandler handler = new()
        {
            Result = Result<RegisteredClientIdentifier, DisableWebhookClientError>.Failure(
                DisableWebhookClientFailures.KeycloakUnavailable("transport failure")),
        };
        WebhookIntegrationRevokedIntegrationEventHandler subscriber = new(
            handler, NullLogger<WebhookIntegrationRevokedIntegrationEventHandler>.Instance);

        var caught = await Should.ThrowAsync<Exception>(
            () => subscriber.Handle(SampleMessage(), CancellationToken.None));

        rule.Match.Matches(caught).ShouldBeTrue(
            "the real handler's own throw site must be exactly what the policy's rule matches");
    }

    [Fact]
    public async Task A_failed_race_path_disable_is_retried_on_the_same_ladder_as_a_failed_revocation_disable()
    {
        var graph = await DiscoverAsync();
        var chain = graph.ChainFor<WebhookClientRaceDisableFailed>();
        chain.ShouldNotBeNull();

        var rule = DisableFailureRuleOf(chain);

        List<TimeSpan> expectedLadder =
        [
            TimeSpan.FromMinutes(1),
            TimeSpan.FromMinutes(2),
            .. Enumerable.Repeat(TimeSpan.FromMinutes(5), 12),
        ];

        for (var attempt = 1; attempt <= 14; attempt++)
        {
            Envelope envelope = new(new WebhookClientRaceDisableFailed("w", "munich")) { Attempts = attempt };
            var created = rule.TryCreateContinuation(
                new WebhookClientDisableFailedException("w", "KEYCLOAK_UNAVAILABLE"), envelope, out var continuation);

            created.ShouldBeTrue($"attempt {attempt} should still be on the retry ladder");
            continuation.ShouldNotBeNull();
            continuation.GetType().Name.ShouldBe("ScheduledRetryContinuation");
            ReadDelay(continuation).ShouldBe(
                expectedLadder[attempt - 1],
                $"attempt {attempt}'s cooldown should match the 1m, 2m, 5m x12 ladder");
        }
    }

    [Fact]
    public async Task The_fifteenth_failed_race_path_disable_attempt_is_dead_lettered()
    {
        var graph = await DiscoverAsync();
        var chain = graph.ChainFor<WebhookClientRaceDisableFailed>();
        chain.ShouldNotBeNull();

        var rule = DisableFailureRuleOf(chain);

        Envelope envelope = new(new WebhookClientRaceDisableFailed("w", "munich")) { Attempts = 15 };
        var created = rule.TryCreateContinuation(
            new WebhookClientDisableFailedException("w", "KEYCLOAK_UNAVAILABLE"), envelope, out var continuation);

        created.ShouldBeTrue();
        continuation.ShouldNotBeNull();
        continuation.GetType().Name.ShouldBe("CompositeContinuation");
        InnerContinuationTypeNames(continuation).ShouldContain(
            "MoveToErrorQueue",
            "the composite must still hold the dead-letter move, not only the signal");
    }

    [Fact]
    public async Task The_exception_the_race_path_handler_throws_on_KeycloakUnavailable_is_the_one_the_rule_matches()
    {
        var graph = await DiscoverAsync();
        var chain = graph.ChainFor<WebhookClientRaceDisableFailed>();
        chain.ShouldNotBeNull();

        var rule = DisableFailureRuleOf(chain);

        StubDisableWebhookClientCommandHandler handler = new()
        {
            Result = Result<RegisteredClientIdentifier, DisableWebhookClientError>.Failure(
                DisableWebhookClientFailures.KeycloakUnavailable("transport failure")),
        };
        WebhookClientRaceDisableFailedHandler subscriber = new(
            handler, NullLogger<WebhookClientRaceDisableFailedHandler>.Instance);

        var caught = await Should.ThrowAsync<Exception>(
            () => subscriber.Handle(new WebhookClientRaceDisableFailed("w", "munich"), CancellationToken.None));

        rule.Match.Matches(caught).ShouldBeTrue(
            "the race-path handler's own throw site must be exactly what the policy's rule matches");
    }

    // Spec 434 (#3080). A dead-lettered disable leaves the client enabled until
    // someone replays it by hand, so the 15th attempt must be visible to an
    // operator. Both chains carry the same rule; the tag says which one died.
    private const string DeadLetterMeterName = "SmartSentinelEye.Identity.WebhookClientDisable";
    private const string DeadLetterInstrumentName = "sse.identity.webhook_client_disable.dead_lettered";

    private static object MessageOf(string kind) => kind switch
    {
        "revocation" => SampleMessage(),
        "race_disable" => new WebhookClientRaceDisableFailed("w", "munich"),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private static async Task<(Mock<IEnvelopeLifecycle> Lifecycle, List<string?> Tags)> ExecuteAttemptAsync(
        string kind, int attempt, Exception failure)
    {
        var graph = await DiscoverAsync();
        var message = MessageOf(kind);
        var chain = graph.ChainFor(message.GetType());
        chain.ShouldNotBeNull();
        var rule = DisableFailureRuleOf(chain);

        Envelope envelope = new(message) { Attempts = attempt };
        rule.TryCreateContinuation(failure, envelope, out var continuation).ShouldBeTrue();

        Mock<IEnvelopeLifecycle> lifecycle = new();
        lifecycle.SetupGet(candidate => candidate.Envelope).Returns(envelope);
        Mock<IWolverineRuntime> runtime = new() { DefaultValue = DefaultValue.Mock };

        List<string?> tags = [];
        using MeterListener listener = new();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == DeadLetterMeterName && instrument.Name == DeadLetterInstrumentName)
            {
                meterListener.EnableMeasurementEvents(instrument);
            }
        };
        static void Record(ReadOnlySpan<KeyValuePair<string, object?>> measurementTags, List<string?> sink)
        {
            foreach (var tag in measurementTags)
            {
                if (tag.Key == "message")
                {
                    sink.Add(tag.Value as string);
                }
            }
        }

        // Both widths: the test fixes the instrument's name and tag, not whether it counts in int or long.
        listener.SetMeasurementEventCallback<long>((_, _, measurementTags, _) => Record(measurementTags, tags));
        listener.SetMeasurementEventCallback<int>((_, _, measurementTags, _) => Record(measurementTags, tags));
        listener.Start();

        await continuation.ExecuteAsync(lifecycle.Object, runtime.Object, DateTimeOffset.UtcNow, activity: null);

        return (lifecycle, tags);
    }

    [Theory]
    [InlineData("revocation")]
    [InlineData("race_disable")]
    public async Task The_fifteenth_failed_attempt_records_one_dead_letter_measurement_tagged_with_the_message_kind(string kind)
    {
        var (_, tags) = await ExecuteAttemptAsync(
            kind, attempt: 15, new WebhookClientDisableFailedException("w", "KEYCLOAK_UNAVAILABLE"));

        tags.ShouldBe([kind], "exactly one measurement, tagged with the chain that dead-lettered");
    }

    [Theory]
    [InlineData("revocation")]
    [InlineData("race_disable")]
    public async Task The_fourteenth_failed_attempt_records_no_dead_letter_measurement(string kind)
    {
        var (_, tags) = await ExecuteAttemptAsync(
            kind, attempt: 14, new WebhookClientDisableFailedException("w", "KEYCLOAK_UNAVAILABLE"));

        tags.ShouldBeEmpty("attempt 14 is rescheduled, not dead-lettered");
    }

    [Theory]
    [InlineData("revocation")]
    [InlineData("race_disable")]
    public async Task The_fifteenth_failed_attempt_still_moves_the_envelope_to_the_dead_letter_queue(string kind)
    {
        WebhookClientDisableFailedException failure = new("w", "KEYCLOAK_UNAVAILABLE");

        var (lifecycle, _) = await ExecuteAttemptAsync(kind, attempt: 15, failure);

        lifecycle.Verify(candidate => candidate.MoveToDeadLetterQueueAsync(failure), Times.Once);
    }

    [Fact]
    public async Task No_other_discovered_chain_gained_a_failure_rule()
    {
        var graph = await DiscoverAsync();

        HandlerChain[] others = [.. graph.AllChains()
            .Where(chain => chain.MessageType != typeof(WebhookIntegrationRevokedV1)
                && chain.MessageType != typeof(WebhookClientRaceDisableFailed))];
        others.ShouldNotBeEmpty("otherwise this proves nothing about scoping");

        foreach (var chain in others)
        {
            chain.Failures.ShouldBeEmpty(
                $"{chain.MessageType.Name}'s chain gained a failure rule nothing asked it to have");
        }
    }

    private static WebhookIntegrationRevokedV1 SampleMessage() => new(
        "w",
        DateTimeOffset.Parse("2026-05-29T10:00:00Z", System.Globalization.CultureInfo.InvariantCulture),
        new EventMetadata(Guid.CreateVersion7(), DateTimeOffset.UtcNow, "munich", null));

    private sealed class StubDisableWebhookClientCommandHandler
        : ICommandHandler<DisableWebhookClientCommand, Result<RegisteredClientIdentifier, DisableWebhookClientError>>
    {
        public Result<RegisteredClientIdentifier, DisableWebhookClientError> Result { get; set; } =
            Result<RegisteredClientIdentifier, DisableWebhookClientError>.Success(RegisteredClientIdentifier.New());

        public Task<Result<RegisteredClientIdentifier, DisableWebhookClientError>> HandleAsync(
            DisableWebhookClientCommand command, CancellationToken cancellationToken) =>
            Task.FromResult(Result);
    }
}
