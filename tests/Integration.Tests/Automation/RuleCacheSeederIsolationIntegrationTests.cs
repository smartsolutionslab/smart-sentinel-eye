using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SmartSentinelEye.Automation.Application.Evaluation;
using SmartSentinelEye.Automation.Domain.Rule;
using SmartSentinelEye.Automation.Infrastructure.Cache;
using SmartSentinelEye.Automation.Infrastructure.Persistence;
using SmartSentinelEye.Integration.Tests.Fixtures;
using SmartSentinelEye.Shared.Kernel;
using RuleAggregate = SmartSentinelEye.Automation.Domain.Rule.Rule;

namespace SmartSentinelEye.Integration.Tests.Automation;

[Collection(AspireCollection.Name)]
public sealed class RuleCacheSeederIsolationIntegrationTests(AspireFixture aspire) : IAsyncLifetime
{
    private const string Source = "isolation-plc";
    private const string Kind = "PlcCycleStart";

    private static readonly FabIdentifier Fab = FabIdentifier.From("munich");

    public async ValueTask InitializeAsync()
    {
        await aspire.ResetAutomationAsync();
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task A_rule_stored_from_a_name_beginning_with_the_separator_is_left_out_by_identifier_and_every_other_active_rule_is_seeded_and_counted()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var first = ActiveRule($"iso-a-{suffix}", new RuleAction.SetVariableValue("oeeLine1", "100"));
        var legacy = ActiveRule($"iso-b-{suffix}", new RuleAction.SetVariableValue("|", "1"));
        var last = ActiveRule($"iso-c-{suffix}", new RuleAction.SetVariableValue("oeeLine2", "200"));
        await SaveAsync(first);
        await SaveAsync(legacy);
        await SaveAsync(last);
        RecordingLogger logger = new();
        InMemoryRuleCache cache = new();
        RuleCacheSeederHostedService seeder = new(new Factory(aspire), cache, logger);

        await seeder.StartAsync(CancellationToken.None);

        var entries = logger.Snapshot();
        var errors = entries.Where(entry => entry.Level == LogLevel.Error).ToList();
        var described = string.Join(
            " || ",
            errors.Select(entry => $"{entry.Message} [{entry.Exception?.Message}]"));
        errors.Count(entry => entry.Message.Contains(legacy.Id.ToString(), StringComparison.OrdinalIgnoreCase))
            .ShouldBe(1, $"the rule that does not compile is named by its identifier, once. Errors: {described}");
        errors.ShouldNotContain(
            entry => entry.Message.Contains("Rule cache seeding failed", StringComparison.Ordinal),
            $"Errors: {described}");
        cache.LookupActive(Fab, Source, Kind).Select(rule => rule.Identifier)
            .ShouldBe([first.Id, last.Id], ignoreOrder: true);
        entries.Count(entry => entry.Level == LogLevel.Information
                && entry.Message.Contains("with 2 Active rule(s); 1 left out", StringComparison.Ordinal))
            .ShouldBe(1);
    }

    [Fact]
    public async Task A_failure_other_than_a_parse_error_still_fails_the_seeding_as_a_whole()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var first = ActiveRule($"iso-a-{suffix}", new RuleAction.SetVariableValue("oeeLine1", "100"));
        var second = ActiveRule($"iso-b-{suffix}", new RuleAction.SetVariableValue("oeeLine2", "200"));
        var third = ActiveRule($"iso-c-{suffix}", new RuleAction.SetVariableValue("oeeLine3", "300"));
        await SaveAsync(first);
        await SaveAsync(second);
        await SaveAsync(third);
        InvalidOperationException planted = new("planted failure for the second rule");
        RecordingLogger logger = new();
        InMemoryRuleCache inner = new();
        FailingCache cache = new(inner, second.Id, planted);
        RuleCacheSeederHostedService seeder = new(new Factory(aspire), cache, logger);

        await seeder.StartAsync(CancellationToken.None);

        var errors = logger.Snapshot().Where(entry => entry.Level == LogLevel.Error).ToList();
        errors.Count.ShouldBe(1);
        errors[0].Message.ShouldStartWith("Rule cache seeding failed");
        errors[0].Exception.ShouldBeSameAs(planted);
        errors.ShouldNotContain(
            entry => entry.Message.Contains(second.Id.ToString(), StringComparison.OrdinalIgnoreCase));
        // The seeder reads the rows without an ORDER BY, so which rules precede the failing one is the database's
        // choice; the attempts the cache saw say what "before" and "after" mean for this run.
        cache.Attempted.ShouldContain(second.Id);
        cache.Attempted[^1].ShouldBe(second.Id, "the rules after the failing one are never reached");
        var seededBefore = cache.Attempted.Where(identifier => identifier != second.Id).ToList();
        inner.Count.ShouldBe(seededBefore.Count);
        inner.LookupActive(Fab, Source, Kind).Select(rule => rule.Identifier)
            .ShouldBe(seededBefore, ignoreOrder: true);
    }

    private static RuleAggregate ActiveRule(string name, RuleAction action)
    {
        var clock = new FixedClock(DateTimeOffset.UtcNow);
        var rule = RuleAggregate.Create(
            Fab,
            RuleName.From(name),
            TriggerSource.From(Source),
            TriggerKind.From(Kind),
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

    private sealed class FailingCache(IRuleCache inner, RuleIdentifier failing, Exception failure) : IRuleCache
    {
        public List<RuleIdentifier> Attempted { get; } = [];

        public int Count => inner.Count;

        public IReadOnlyList<CompiledRule> LookupActive(FabIdentifier fab, string triggerSource, string triggerKind) =>
            inner.LookupActive(fab, triggerSource, triggerKind);

        public void Upsert(RuleAggregate rule)
        {
            Attempted.Add(rule.Id);
            if (rule.Id == failing)
            {
                throw failure;
            }

            inner.Upsert(rule);
        }

        public void Remove(RuleIdentifier rule) => inner.Remove(rule);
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
        private readonly List<(LogLevel Level, string Message, Exception? Exception)> entries = [];

        public List<(LogLevel Level, string Message, Exception? Exception)> Snapshot()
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
                entries.Add((logLevel, formatter(state, exception), exception));
            }
        }
    }
}
