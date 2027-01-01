using SmartSentinelEye.Automation.Application.Commands;
using SmartSentinelEye.Shared.Contracts.EventIngestion;
using SmartSentinelEye.Shared.Contracts.SystemVariables;

namespace SmartSentinelEye.Architecture.Tests.Messaging;

public sealed class TransactionalHandlingTests
{
    [Fact]
    public async Task Evaluating_rules_for_an_event_writes_nothing_to_the_database()
    {
        await using var automation = await DurableOutboxComposition.StartAsync("automation");

        automation.IsTransactional<FabEventIngestedV1>().ShouldBeFalse();
    }

    [Fact]
    public async Task A_message_type_that_is_not_listed_keeps_its_transaction()
    {
        await using var automation = await DurableOutboxComposition.StartAsync("automation");

        automation.IsTransactional<PublishRuleCommand>().ShouldBeTrue();
    }

    [Fact]
    public async Task A_context_that_lists_no_type_keeps_every_transaction()
    {
        await using var systemVariables = await DurableOutboxComposition.StartAsync("system-variables");

        systemVariables.IsTransactional<SystemVariableValueRequestedV1>().ShouldBeTrue();
    }
}
