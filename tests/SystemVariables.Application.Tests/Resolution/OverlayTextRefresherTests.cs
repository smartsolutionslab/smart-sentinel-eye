using SmartSentinelEye.Shared.Contracts.SystemVariables;
using SmartSentinelEye.Shared.Kernel;
using SmartSentinelEye.SystemVariables.Application.Resolution;
using SmartSentinelEye.SystemVariables.Application.Tests.Fakes;
using SmartSentinelEye.SystemVariables.Domain.Tests.Variable.Builders;
using SmartSentinelEye.SystemVariables.Domain.Variable;

namespace SmartSentinelEye.SystemVariables.Application.Tests.Resolution;

public class OverlayTextRefresherTests
{
    private static readonly UnpushedChange Change = new(
        FabIdentifier.From("munich"),
        VariableName.From("oeeLine1"),
        new DateTimeOffset(2026, 10, 27, 8, 0, 0, TimeSpan.Zero),
        OperatorIdentifier.From(Guid.CreateVersion7()));

    private readonly FakeEventBus bus = new();
    private readonly InMemoryReverseIndex index = new();
    private readonly FakeOverlayTextVersions versions = new();
    private readonly InMemoryVariableRepository variables = new();

    [Fact]
    public async Task The_push_carries_the_values_stored_now_and_the_next_version()
    {
        var overlay = Guid.CreateVersion7();
        index.TryUpsertOverlayReferences(overlay, 1, ["OEE {{oeeLine1}} of {{archived}}"]);
        versions.Seed(overlay, FakeOverlayTextVersions.Floor + 3);
        variables.Add(new VariableBuilder()
            .Named("oeeLine1").OfType(VariableType.Number)
            .WithInitialValue(new VariableValue.NumberValue(82.5)).Build());

        await Refresher().RefreshAsync(overlay, Change, CancellationToken.None);

        var pushed = bus.Published.ShouldHaveSingleItem().ShouldBeOfType<ResolvedOverlayTextChangedV3>();
        pushed.Overlay.ShouldBe(overlay);
        pushed.Version.ShouldBe(FakeOverlayTextVersions.Floor + 4);
        pushed.Texts.ShouldHaveSingleItem().Resolved.ShouldBe("OEE 82.5 of {{archived}}");
        pushed.Metadata.Fab.ShouldBe("munich");
        pushed.Metadata.RootIngestedAt.ShouldBeNull("a push held back by an outage is no sample of the latency leg");
    }

    [Fact]
    public async Task An_overlay_archived_in_the_meantime_is_not_pushed()
    {
        await Refresher().RefreshAsync(Guid.CreateVersion7(), Change, CancellationToken.None);

        bus.Published.ShouldBeEmpty();
        versions.AdvanceCalls.ShouldBeEmpty();
    }

    private OverlayTextRefresher Refresher() =>
        new(bus, index, versions, new VariableSnapshotBuilder(variables), new Resolver());
}
