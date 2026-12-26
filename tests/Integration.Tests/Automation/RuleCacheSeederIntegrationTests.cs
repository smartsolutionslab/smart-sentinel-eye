using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SmartSentinelEye.Automation.Domain.Rule;
using SmartSentinelEye.Automation.Infrastructure.Cache;
using SmartSentinelEye.Automation.Infrastructure.Persistence;
using SmartSentinelEye.Integration.Tests.Fixtures;
using SmartSentinelEye.Shared.Kernel;
using RuleAggregate = SmartSentinelEye.Automation.Domain.Rule.Rule;

namespace SmartSentinelEye.Integration.Tests.Automation;

[Collection(AspireCollection.Name)]
public sealed class RuleCacheSeederIntegrationTests(AspireFixture aspire) : IAsyncLifetime
{
    private const string Source = "seeder-plc";
    private const string Kind = "PlcCycleStart";

    private static readonly FabIdentifier Fab = FabIdentifier.From("munich");

    public async ValueTask InitializeAsync()
    {
        await aspire.ResetAutomationAsync();
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task A_rule_whose_stored_action_does_not_compile_is_left_out_and_every_other_active_rule_is_seeded()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var first = ActiveRule($"seed-a-{suffix}", "oeeLine1", "100");
        var broken = ActiveRule($"seed-b-{suffix}", "line", "1|1");
        var last = ActiveRule($"seed-c-{suffix}", "oeeLine2", "200");
        await SaveAsync(first);
        await SaveAsync(broken);
        await SaveAsync(last);
        RecordingLogger logger = new();
        InMemoryRuleCache cache = new();
        RuleCacheSeederHostedService seeder = new(new Factory(aspire), cache, logger);

        await seeder.StartAsync(CancellationToken.None);

        var errors = logger.Snapshot().Where(entry => entry.Level == LogLevel.Error).ToList();
        errors.Count(entry => entry.Message.Contains(broken.Id.ToString(), StringComparison.OrdinalIgnoreCase))
            .ShouldBe(1, "the rule that does not compile is named by its identifier, once");
        errors.ShouldNotContain(entry => entry.Message.Contains("Rule cache seeding failed", StringComparison.Ordinal));
        cache.LookupActive(Fab, Source, Kind).Select(rule => rule.Identifier)
            .ShouldBe([first.Id, last.Id], ignoreOrder: true);
    }

    private static RuleAggregate ActiveRule(string name, string variableName, string valueExpression)
    {
        var clock = new FixedClock(DateTimeOffset.UtcNow);
        var rule = RuleAggregate.Create(
            Fab,
            RuleName.From(name),
            TriggerSource.From(Source),
            TriggerKind.From(Kind),
            RulePredicate.From("$.payload.cycleTime <= 30"),
            RuleAction.SetVariableValue.From(variableName, valueExpression),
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

    private sealed class Factory(AspireFixture aspire) : IDbContextFactory<AutomationDbContext>
    {
        public AutomationDbContext CreateDbContext() =>
            aspire.CreateAutomationDbContextAsync().GetAwaiter().GetResult();

        public Task<AutomationDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            aspire.CreateAutomationDbContextAsync(cancellationToken);
    }

    private sealed class RecordingLogger : ILogger<RuleCacheSeederHostedService>
    {
        private readonly Lock gate = new();
        private readonly List<(LogLevel Level, string Message)> entries = [];

        public List<(LogLevel Level, string Message)> Snapshot()
        {
            lock (gate)
            {
                return [.. entries];
            }
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            lock (gate)
            {
                entries.Add((logLevel, formatter(state, exception)));
            }
        }
    }
}
