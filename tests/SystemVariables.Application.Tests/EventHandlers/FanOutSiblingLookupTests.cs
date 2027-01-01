using Microsoft.Extensions.Logging.Abstractions;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.SystemVariables.Application.EventHandlers;
using SmartSentinelEye.SystemVariables.Application.Resolution;
using SmartSentinelEye.SystemVariables.Application.Tests.Fakes;
using SmartSentinelEye.SystemVariables.Application.Tests.Support;
using SmartSentinelEye.SystemVariables.Domain.Tests.Variable.Builders;
using SmartSentinelEye.SystemVariables.Domain.Variable;
using SmartSentinelEye.SystemVariables.Domain.Variable.Events;

namespace SmartSentinelEye.SystemVariables.Application.Tests.EventHandlers;

public class FanOutSiblingLookupTests
{
    private static readonly DateTimeOffset At = new(2026, 6, 2, 10, 15, 30, TimeSpan.Zero);
    private static readonly VariableIdentifier Changed = VariableIdentifier.From(Guid.Parse("0f3a9c21-7b64-4d85-9e10-5a2c8b7d3e46"));
    private static readonly OperatorIdentifier Operator = OperatorIdentifier.From(Guid.Parse("d1e2f3a4-b5c6-4d7e-8f90-a1b2c3d4e5f6"));
    private static readonly FabIdentifier Munich = FabIdentifier.From("munich");

    private static readonly Dictionary<Guid, IReadOnlyList<string>?> ThreeOverlays = new()
    {
        [Guid.Parse("a1a1a1a1-0000-4000-8000-00000000000a")] = ["{{oee}} on {{shift}}"],
        [Guid.Parse("b2b2b2b2-0000-4000-8000-00000000000b")] = ["{{oee}}", "{{shift}} {{neverDefined}}"],
        [Guid.Parse("c3c3c3c3-0000-4000-8000-00000000000c")] = ["{{neverDefined}} {{oee}} {{shift}}"],
    };

    [Fact]
    public async Task A_changed_value_reads_a_variable_that_several_overlays_share_once()
    {
        var variables = Variables();
        VariableValueChangedDomainEventHandler handler = new(
            new TypeRecordingEventBus(),
            new ListedReverseIndex([.. ThreeOverlays.Keys], ThreeOverlays),
            new FakeOverlayTextVersions(),
            variables,
            new Resolver(),
            NullLogger<VariableValueChangedDomainEventHandler>.Instance);

        await handler.Handle(
            new VariableValueChangedDomainEvent(
                Changed,
                Munich,
                VariableName.From("oee"),
                VariableType.Number,
                new VariableValue.NumberValue(82.5),
                At,
                Operator,
                null,
                Option<DateTimeOffset>.None),
            CancellationToken.None);

        variables.NameLookups.Select(name => name.Value).ShouldBe(["shift", "neverDefined"]);
    }

    [Fact]
    public async Task An_archived_variable_reads_a_variable_that_several_overlays_share_once()
    {
        var variables = Variables();
        VariableArchivedDomainEventHandler handler = new(
            new TypeRecordingEventBus(),
            new ListedReverseIndex([.. ThreeOverlays.Keys], ThreeOverlays),
            new FakeOverlayTextVersions(),
            variables,
            new Resolver(),
            NullLogger<VariableArchivedDomainEventHandler>.Instance);

        await handler.Handle(
            new VariableArchivedDomainEvent(Changed, Munich, VariableName.From("oee"), At, Operator),
            CancellationToken.None);

        variables.NameLookups.Select(name => name.Value).ShouldBe(["shift", "neverDefined"]);
    }

    private static InMemoryVariableRepository Variables()
    {
        InMemoryVariableRepository variables = new();
        variables.Add(new VariableBuilder()
            .WithFab("munich")
            .Named("shift")
            .OfType(VariableType.String)
            .WithInitialValue(new VariableValue.StringValue("B-shift"))
            .At(At)
            .Build());
        return variables;
    }
}
