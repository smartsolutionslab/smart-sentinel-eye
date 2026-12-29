using Microsoft.Extensions.Logging;
using SmartSentinelEye.Automation.Application.Evaluation;
using SmartSentinelEye.Automation.Domain.Rule;
using SmartSentinelEye.Shared.CQRS;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Automation.Application.Commands.Handlers;

public sealed class ArchiveRuleCommandHandler(
    IRuleRepository rules,
    IRuleCache cache,
    IClock clock,
    ILogger<ArchiveRuleCommandHandler> logger)
    : ICommandHandler<ArchiveRuleCommand, Result<RuleIdentifier, ArchiveRuleError>>
{
    public async Task<Result<RuleIdentifier, ArchiveRuleError>> HandleAsync(
        ArchiveRuleCommand command,
        CancellationToken cancellationToken)
    {
        Ensure.That(command).IsNotNull();

        var (fab, name, expectedVersion) = command;

        var found = await rules
            .GetByNameAsync(fab, name, cancellationToken);
        if (!found.HasValue)
        {
            return Failure(ArchiveRuleFailures.RuleNotFound(name.Value));
        }

        var rule = found.Value;

        // ADR-0113 Layer 1: refuse an edit built on a view of the rule that has
        // since moved. Checked before any mutation so nothing is applied on top
        // of stale intent.
        if (rule.Version != expectedVersion)
        {
            return Failure(ArchiveRuleFailures.RuleStale(name.Value, expectedVersion, rule.Version));
        }
        rule.Archive(clock);
        // A caller who disconnects now must not stop the cache from following what the database stores.
        await rules.SaveAsync(CancellationToken.None);

        // Live cache eviction so the next matching event is not
        // evaluated against the archived rule.
        cache.Remove(rule.Id);

        logger.ArchivedRule(rule.Id, name);

        return Success(rule.Id);
    }
}
