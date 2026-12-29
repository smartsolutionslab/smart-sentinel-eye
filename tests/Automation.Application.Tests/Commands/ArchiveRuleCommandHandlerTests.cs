using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using SmartSentinelEye.Automation.Application.Commands;
using SmartSentinelEye.Automation.Application.Commands.Handlers;
using SmartSentinelEye.Automation.Application.Tests.Fakes;
using SmartSentinelEye.Automation.Domain.Rule;
using SmartSentinelEye.Automation.Domain.Tests.Rule;
using RuleAggregate = SmartSentinelEye.Automation.Domain.Rule.Rule;

namespace SmartSentinelEye.Automation.Application.Tests.Commands;

public class ArchiveRuleCommandHandlerTests
{
    private static readonly DateTimeOffset Now =
        DateTimeOffset.Parse("2026-05-28T08:00:00Z", CultureInfo.InvariantCulture);

    private static RuleAggregate Seed(InMemoryRuleRepository repo)
    {
        var rule = new RuleBuilder().WithClock(Now).Build();
        repo.Add(rule);
        return rule;
    }

    [Fact]
    public async Task Archives_an_Active_rule_and_evicts_it_from_the_cache()
    {
        InMemoryRuleRepository repo = new();
        InMemoryRuleCache cache = new();
        var seeded = Seed(repo);
        seeded.Publish(new FakeClock(Now.AddHours(1)));
        cache.Upsert(seeded);

        ArchiveRuleCommandHandler handler = new(
            repo, cache, new FakeClock(Now.AddHours(2)),
            NullLogger<ArchiveRuleCommandHandler>.Instance);

        var result = await handler.HandleAsync(
            new ArchiveRuleCommand(FabIdentifier.From("munich"), seeded.Name, 0), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        seeded.State.ShouldBe(RuleState.Archived);
        cache.Count.ShouldBe(0);
        repo.SaveCallCount.ShouldBe(1);
    }

    [Fact]
    public async Task An_archived_rule_leaves_the_cache_even_when_the_caller_disconnects_during_the_save()
    {
        using CancellationTokenSource request = new();
        InMemoryRuleRepository repo = new() { DisconnectsDuringSave = request };
        InMemoryRuleCache cache = new();
        var seeded = Seed(repo);
        seeded.Publish(new FakeClock(Now.AddHours(1)));
        cache.Upsert(seeded);

        ArchiveRuleCommandHandler handler = new(
            repo, cache, new FakeClock(Now.AddHours(2)),
            NullLogger<ArchiveRuleCommandHandler>.Instance);

        await handler.HandleAsync(
            new ArchiveRuleCommand(FabIdentifier.From("munich"), seeded.Name, 0), request.Token);

        cache.Count.ShouldBe(0);
    }

    [Fact]
    public async Task Unknown_rule_returns_RuleNotFound()
    {
        InMemoryRuleRepository repo = new();
        InMemoryRuleCache cache = new();

        ArchiveRuleCommandHandler handler = new(
            repo, cache, new FakeClock(Now),
            NullLogger<ArchiveRuleCommandHandler>.Instance);

        var result = await handler.HandleAsync(
            new ArchiveRuleCommand(FabIdentifier.From("munich"), RuleName.From("ghost"), 0), CancellationToken.None);

        result.IsSuccess.ShouldBeFalse();
        result.Error.ShouldBeOfType<ArchiveRuleError.RuleNotFound>();
    }
}
