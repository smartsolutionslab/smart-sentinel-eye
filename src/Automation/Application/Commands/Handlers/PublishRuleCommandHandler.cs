using Microsoft.Extensions.Logging;
using SmartSentinelEye.Automation.Application.Ael;
using SmartSentinelEye.Automation.Application.Evaluation;
using SmartSentinelEye.Automation.Domain.Rule;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Automation.Application.Commands.Handlers;

public sealed class PublishRuleCommandHandler(
    IRuleRepository rules,
    IRuleCache cache,
    IClock clock,
    ILogger<PublishRuleCommandHandler> logger)
    : ICommandHandler<PublishRuleCommand, Result<RuleIdentifier, PublishRuleError>>
{
    public async Task<Result<RuleIdentifier, PublishRuleError>> HandleAsync(
        PublishRuleCommand command, CancellationToken cancellationToken)
    {
        Ensure.That(command).IsNotNull();

        var (fab, name, expectedVersion) = command;

        var found = await rules
            .GetByNameAsync(fab, name, cancellationToken);
        if (!found.HasValue)
        {
            return Failure(PublishRuleFailures.RuleNotFound(name.Value));
        }

        var rule = found.Value;

        // ADR-0113 Layer 1: refuse an edit built on a view of the rule that has
        // since moved. Checked before any mutation so nothing is applied on top
        // of stale intent.
        if (rule.Version != expectedVersion)
        {
            return Failure(PublishRuleFailures.RuleStale(name.Value, expectedVersion, rule.Version));
        }

        // Compiled before the state changes: the cache compiles after the commit, when a refusal comes too late.
        try
        {
            _ = CompiledRule.From(rule);
        }
        catch (AelParseException exception)
        {
            return Failure(PublishRuleFailures.RuleDoesNotCompile(name.Value, exception.Message));
        }

        rule.Publish(clock);

        // A caller who disconnects now must not stop the cache from following what the database stores.
        await rules.SaveAsync(CancellationToken.None);

        // Live cache add so the rule is evaluated against the next
        // incoming event without waiting for a process restart.
        cache.Upsert(rule);

        logger.PublishedRule(rule.Id, name);

        return Success(rule.Id);
    }
}
