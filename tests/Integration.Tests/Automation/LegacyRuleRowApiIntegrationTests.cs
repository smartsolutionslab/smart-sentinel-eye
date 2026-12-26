using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SmartSentinelEye.Automation.Domain.Rule;
using SmartSentinelEye.Integration.Tests.Fixtures;
using SmartSentinelEye.Shared.Kernel;
using RuleAggregate = SmartSentinelEye.Automation.Domain.Rule.Rule;

namespace SmartSentinelEye.Integration.Tests.Automation;

[Collection(AspireCollection.Name)]
public sealed class LegacyRuleRowApiIntegrationTests(AspireFixture aspire) : IAsyncLifetime
{
    private static readonly FabIdentifier Fab = FabIdentifier.From("munich");

    public async ValueTask InitializeAsync()
    {
        await aspire.ResetAutomationAsync();
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task A_rule_stored_from_a_name_beginning_with_the_separator_is_listed_with_the_other_rules_of_its_fab()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var valid = ActiveRule($"legacy-a-{suffix}", new RuleAction.SetVariableValue("oeeLine1", "100"));
        var legacy = ActiveRule($"legacy-b-{suffix}", new RuleAction.SetVariableValue("|", "1"));
        await SaveAsync(valid);
        await SaveAsync(legacy);
        using var rules = await aspire.CreateAdminClientAsync("automation");

        var response = await rules.GetAsync("/rules?fabId=munich");

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var listed = (await response.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().ToList();
        listed.Select(rule => rule.GetProperty("name").GetString())
            .ShouldBe([valid.Name.Value, legacy.Name.Value], ignoreOrder: true);
        var action = listed.Single(rule => rule.GetProperty("name").GetString() == legacy.Name.Value)
            .GetProperty("action");
        action.GetProperty("variableName").GetString().ShouldBe(string.Empty);
        action.GetProperty("valueExpression").GetString().ShouldBe("|1");
    }

    [Fact]
    public async Task A_rule_stored_from_a_name_beginning_with_the_separator_can_be_archived()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var legacy = ActiveRule($"legacy-b-{suffix}", new RuleAction.SetVariableValue("|", "1"));
        await SaveAsync(legacy);
        int version;
        await using (var context = await aspire.CreateAutomationDbContextAsync())
        {
            version = await context.Database
                .SqlQuery<int>($"SELECT version AS \"Value\" FROM rules WHERE rule_id = {legacy.Id.Value}")
                .SingleAsync();
        }

        using var rules = await aspire.CreateAdminClientAsync("automation");

        var response = await rules.SendAsync(RuleRequests.Conditional(legacy.Name.Value, "archive", version));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
    }

    private static RuleAggregate ActiveRule(string name, RuleAction action)
    {
        var clock = new FixedClock(DateTimeOffset.UtcNow);
        var rule = RuleAggregate.Create(
            Fab,
            RuleName.From(name),
            TriggerSource.From("legacy-plc"),
            TriggerKind.From("PlcCycleStart"),
            RulePredicate.From("$.payload.cycleTime <= 30"),
            action,
            OperatorIdentifier.From(Guid.CreateVersion7()),
            clock);
        rule.Publish(clock);
        return rule;
    }

    private async Task SaveAsync(RuleAggregate rule)
    {
        await using var context = await aspire.CreateAutomationDbContextAsync();
        context.Rules.Add(rule);
        await context.SaveChangesAsync();
    }

    private sealed class FixedClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; } = utcNow;
    }
}
