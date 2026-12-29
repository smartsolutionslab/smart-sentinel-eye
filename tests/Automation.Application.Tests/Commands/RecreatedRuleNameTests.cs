using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using SmartSentinelEye.Automation.Application.Commands;
using SmartSentinelEye.Automation.Application.Commands.Handlers;
using SmartSentinelEye.Automation.Application.Tests.Fakes;
using SmartSentinelEye.Automation.Domain.Rule;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Automation.Application.Tests.Commands;

/// <summary>
/// A rule cannot be edited, so correcting one means archiving it and creating it again under the same name.
/// A page that still shows the old rule must not act on the new one.
/// </summary>
public class RecreatedRuleNameTests
{
    private static readonly FabIdentifier Munich = FabIdentifier.From("munich");
    private static readonly RuleName HighOee = RuleName.From("high-oee");

    private readonly InMemoryRuleRepository rules = new();
    private readonly InMemoryRuleCache cache = new();
    private readonly FakeClock clock = new(DateTimeOffset.Parse("2026-05-28T08:00:00Z", CultureInfo.InvariantCulture));

    [Fact]
    public async Task Publishing_the_old_rule_does_not_publish_the_one_created_after_it()
    {
        var seen = await CreateAsync(Munich);
        await ArchiveAsync(seen);
        await CreateAsync(Munich);

        PublishRuleCommandHandler publish = new(rules, cache, clock, NullLogger<PublishRuleCommandHandler>.Instance);
        var result = await publish.HandleAsync(new PublishRuleCommand(Munich, HighOee, seen), CancellationToken.None);

        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe("RULE_STALE");
        rules.Rules[^1].State.ShouldBe(RuleState.Draft);
    }

    [Fact]
    public async Task Archiving_the_old_rule_does_not_archive_the_one_created_after_it()
    {
        var seen = await CreateAsync(Munich);
        await ArchiveAsync(seen);
        await CreateAsync(Munich);

        var result = await ArchiveAsync(seen);

        result.IsFailure.ShouldBeTrue();
        rules.Rules[^1].State.ShouldBe(RuleState.Draft);
    }

    [Fact]
    public async Task An_archived_rule_of_another_fab_does_not_count()
    {
        await ArchiveAsync(await CreateAsync(Munich));

        (await CreateAsync(FabIdentifier.From("dresden"))).ShouldBe(0);
    }

    private async Task<int> CreateAsync(FabIdentifier fab)
    {
        CreateRuleCommandHandler create = new(rules, clock, NullLogger<CreateRuleCommandHandler>.Instance);
        CreateRuleCommand createRuleCommand = new(
            fab,
            HighOee,
            TriggerSource.From("plc"),
            TriggerKind.From("PlcCycleStart"),
            RulePredicate.From("$.payload.cycleTime <= 30"),
            RuleAction.SetVariableValue.From("oeeLine1", "100"),
            OperatorIdentifier.From(Guid.CreateVersion7()));

        (await create.HandleAsync(createRuleCommand, CancellationToken.None)).IsSuccess.ShouldBeTrue();
        return rules.Rules[^1].Version;
    }

    private Task<Result<RuleIdentifier, ArchiveRuleError>> ArchiveAsync(int expectedVersion)
    {
        ArchiveRuleCommandHandler archive = new(rules, cache, clock, NullLogger<ArchiveRuleCommandHandler>.Instance);
        return archive.HandleAsync(new ArchiveRuleCommand(Munich, HighOee, expectedVersion), CancellationToken.None);
    }
}
