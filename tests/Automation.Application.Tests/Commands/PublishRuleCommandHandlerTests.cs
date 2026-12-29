using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using SmartSentinelEye.Automation.Application.Commands;
using SmartSentinelEye.Automation.Application.Commands.Handlers;
using SmartSentinelEye.Automation.Application.Tests.Fakes;
using SmartSentinelEye.Automation.Domain.Rule;
using SmartSentinelEye.Automation.Domain.Tests.Rule;
using RuleAggregate = SmartSentinelEye.Automation.Domain.Rule.Rule;

namespace SmartSentinelEye.Automation.Application.Tests.Commands;

public class PublishRuleCommandHandlerTests
{
    private static readonly DateTimeOffset Now =
        DateTimeOffset.Parse("2026-05-28T08:00:00Z", CultureInfo.InvariantCulture);

    private static RuleAggregate Seed(InMemoryRuleRepository repo, string name = "high-oee-on-fast-cycle")
    {
        var rule = new RuleBuilder().WithName(name).WithClock(Now).Build();
        repo.Add(rule);
        return rule;
    }

    [Fact]
    public async Task Publishes_a_Draft_rule_and_upserts_into_the_cache()
    {
        InMemoryRuleRepository repo = new();
        InMemoryRuleCache cache = new();
        var seeded = Seed(repo);

        PublishRuleCommandHandler handler = new(
            repo, cache, new FakeClock(Now.AddHours(1)),
            NullLogger<PublishRuleCommandHandler>.Instance);

        var result = await handler.HandleAsync(
            new PublishRuleCommand(FabIdentifier.From("munich"), seeded.Name, 0), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        seeded.State.ShouldBe(RuleState.Active);
        cache.Count.ShouldBe(1);
        repo.SaveCallCount.ShouldBe(1);
    }

    [Fact]
    public async Task A_published_rule_enters_the_cache_even_when_the_caller_disconnects_during_the_save()
    {
        using CancellationTokenSource request = new();
        InMemoryRuleRepository repo = new() { DisconnectsDuringSave = request };
        InMemoryRuleCache cache = new();
        var seeded = Seed(repo);

        PublishRuleCommandHandler handler = new(
            repo, cache, new FakeClock(Now.AddHours(1)),
            NullLogger<PublishRuleCommandHandler>.Instance);

        await handler.HandleAsync(
            new PublishRuleCommand(FabIdentifier.From("munich"), seeded.Name, 0), request.Token);

        cache.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Unknown_rule_returns_RuleNotFound()
    {
        InMemoryRuleRepository repo = new();
        InMemoryRuleCache cache = new();

        PublishRuleCommandHandler handler = new(
            repo, cache, new FakeClock(Now),
            NullLogger<PublishRuleCommandHandler>.Instance);

        var result = await handler.HandleAsync(
            new PublishRuleCommand(FabIdentifier.From("munich"), RuleName.From("ghost"), 0), CancellationToken.None);

        result.IsSuccess.ShouldBeFalse();
        result.Error.ShouldBeOfType<PublishRuleError.RuleNotFound>();
    }

    [Fact]
    public async Task Publish_is_idempotent_on_an_already_Active_rule()
    {
        InMemoryRuleRepository repo = new();
        InMemoryRuleCache cache = new();
        var seeded = Seed(repo);

        PublishRuleCommandHandler handler = new(
            repo, cache, new FakeClock(Now.AddHours(1)),
            NullLogger<PublishRuleCommandHandler>.Instance);

        await handler.HandleAsync(new PublishRuleCommand(FabIdentifier.From("munich"), seeded.Name, 0), CancellationToken.None);
        PublishRuleCommandHandler later = new(
            repo, cache, new FakeClock(Now.AddHours(2)),
            NullLogger<PublishRuleCommandHandler>.Instance);
        var second = await later.HandleAsync(
            new PublishRuleCommand(FabIdentifier.From("munich"), seeded.Name, 0), CancellationToken.None);

        second.IsSuccess.ShouldBeTrue();
        seeded.State.ShouldBe(RuleState.Active);
        seeded.PublishedAt!.Value.ShouldBe(Now.AddHours(1));
    }

    [Fact]
    public async Task A_rule_that_does_not_compile_is_refused_and_stays_a_Draft()
    {
        InMemoryRuleRepository repo = new();
        InMemoryRuleCache cache = new();
        var stored = new RuleBuilder()
            .WithAction(RuleAction.SetVariableValue.FromStored("lineSpeed", "||1"))
            .WithClock(Now)
            .Build();
        repo.Add(stored);
        PublishRuleCommandHandler handler = new(
            repo, cache, new FakeClock(Now.AddHours(1)), NullLogger<PublishRuleCommandHandler>.Instance);

        var result = await handler.HandleAsync(
            new PublishRuleCommand(stored.Fab, stored.Name, 0), CancellationToken.None);

        result.IsSuccess.ShouldBeFalse();
        result.Error.Code.ShouldBe("RULE_DOES_NOT_COMPILE");
        stored.State.ShouldBe(RuleState.Draft);
        cache.Count.ShouldBe(0);
    }
}
