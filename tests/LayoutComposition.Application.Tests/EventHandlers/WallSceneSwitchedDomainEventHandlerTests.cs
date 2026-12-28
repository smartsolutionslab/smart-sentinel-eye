using System.Globalization;
using SmartSentinelEye.LayoutComposition.Application.EventHandlers;
using SmartSentinelEye.LayoutComposition.Application.Tests.Fakes;
using SmartSentinelEye.LayoutComposition.Domain.Wall;
using SmartSentinelEye.LayoutComposition.Domain.Wall.Events;
using SmartSentinelEye.Shared.Contracts.LayoutComposition;

namespace SmartSentinelEye.LayoutComposition.Application.Tests.EventHandlers;

/// <summary>
/// Spec 258 US1 (T011), plan.md §3/§4.3. Maps
/// <c>WallSceneSwitchedDomainEvent</c> to <c>WallSceneChangedV1</c> —
/// FR-006's "<c>Metadata.Actor</c> names the operator" for an
/// Operator/Reconfigured cause. The hub broadcast itself is
/// <c>WallSceneChangedV1Handler</c>'s job now (phase-6 remediation): this
/// handler runs pre-commit and must not be the thing that pushes to a
/// kiosk, see <see cref="WallSceneChangedV1HandlerTests"/>.
/// </summary>
public class WallSceneSwitchedDomainEventHandlerTests
{
    private static readonly FabIdentifier Munich = FabIdentifier.From("munich");

    private static readonly DateTimeOffset FixedMoment =
        DateTimeOffset.Parse("2026-09-26T10:00:00Z", CultureInfo.InvariantCulture);

    [Fact]
    public async Task An_Operator_switch_publishes_WallSceneChangedV1_with_Metadata_Actor_set_to_the_operator()
    {
        FakeEventBus bus = new();
        WallSceneSwitchedDomainEventHandler handler = new(bus);

        var wall = WallIdentifier.New();
        var previous = LayoutIdentifier.New();
        var current = LayoutIdentifier.New();
        var by = OperatorIdentifier.From(Guid.CreateVersion7());
        WallSceneSwitchedDomainEvent domainEvent = new(
            Munich, wall, previous, current, SceneVersion.Initial.Next(),
            new SceneSwitchCause.Operator(by), FixedMoment);

        await handler.Handle(domainEvent, CancellationToken.None);

        bus.Published.ShouldHaveSingleItem();
        var v1 = bus.Published.Single().ShouldBeOfType<WallSceneChangedV1>();
        v1.Wall.ShouldBe(wall.Value);
        v1.PreviousLayout.ShouldBe(previous.Value);
        v1.CurrentLayout.ShouldBe(current.Value);
        v1.SceneVersion.ShouldBe(1L);
        v1.Cause.ShouldBe("Operator");
        v1.Rule.ShouldBeNull();
        v1.CausingEventIdentifier.ShouldBeNull();
        v1.Metadata.Actor.ShouldBe(by.Value);
        v1.Metadata.RootIngestedAt.ShouldBeNull();
        v1.Metadata.Fab.ShouldBe("munich");
    }

    [Fact]
    public async Task A_Reconfigured_switch_publishes_Cause_Reconfigured_with_Metadata_Actor_set_to_the_editor()
    {
        FakeEventBus bus = new();
        WallSceneSwitchedDomainEventHandler handler = new(bus);
        var editor = OperatorIdentifier.From(Guid.CreateVersion7());
        WallSceneSwitchedDomainEvent domainEvent = new(
            Munich, WallIdentifier.New(), LayoutIdentifier.New(), LayoutIdentifier.New(), SceneVersion.Initial.Next(),
            new SceneSwitchCause.Reconfigured(editor), FixedMoment);

        await handler.Handle(domainEvent, CancellationToken.None);

        var v1 = bus.Published.Single().ShouldBeOfType<WallSceneChangedV1>();
        v1.Cause.ShouldBe("Reconfigured");
        v1.Rule.ShouldBeNull();
        v1.CausingEventIdentifier.ShouldBeNull();
        v1.Metadata.Actor.ShouldBe(editor.Value);
    }

    [Fact]
    public async Task A_Rule_switch_forwards_when_the_causing_event_was_accepted()
    {
        FakeEventBus bus = new();
        WallSceneSwitchedDomainEventHandler handler = new(bus);
        var rule = RuleIdentifier.From(Guid.CreateVersion7());
        var causingEvent = CausingEventIdentifier.From(Guid.CreateVersion7());
        var accepted = FixedMoment.AddMilliseconds(-150);
        WallSceneSwitchedDomainEvent domainEvent = new(
            Munich, WallIdentifier.New(), LayoutIdentifier.New(), LayoutIdentifier.New(), SceneVersion.Initial.Next(),
            new SceneSwitchCause.Rule(rule, causingEvent, Option<DateTimeOffset>.Some(accepted)), FixedMoment);

        await handler.Handle(domainEvent, CancellationToken.None);

        var v1 = bus.Published.ShouldHaveSingleItem().ShouldBeOfType<WallSceneChangedV1>();
        v1.Cause.ShouldBe("Rule");
        v1.Rule.ShouldBe(rule.Value);
        v1.CausingEventIdentifier.ShouldBe(causingEvent.Value);
        v1.Metadata.Actor.ShouldBeNull();
        v1.Metadata.OccurredAt.ShouldBe(FixedMoment);
        v1.Metadata.RootIngestedAt.ShouldBe(accepted);
    }
}
