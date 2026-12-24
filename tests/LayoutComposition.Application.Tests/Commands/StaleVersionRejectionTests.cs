using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using SmartSentinelEye.LayoutComposition.Application.Commands;
using SmartSentinelEye.LayoutComposition.Application.Commands.Handlers;
using SmartSentinelEye.LayoutComposition.Application.Tests.Fakes;
using SmartSentinelEye.LayoutComposition.Domain.Tests.Layout.Builders;

namespace SmartSentinelEye.LayoutComposition.Application.Tests.Commands;

/// <summary>
/// ADR-0113 Layer 1: every mutating command refuses an expected version that
/// no longer matches the chain. Each test also asserts the aggregate was left
/// alone — the check is only worth having if it runs *before* the mutation,
/// and a handler that rejected after mutating would still return the right
/// error while corrupting state.
/// </summary>
public class StaleVersionRejectionTests
{
    private static readonly FabIdentifier Munich = FabIdentifier.From("munich");

    private const int Stale = 41;

    private static readonly DateTimeOffset FixedMoment =
        DateTimeOffset.Parse("2026-05-26T10:00:00Z", CultureInfo.InvariantCulture);

    [Fact]
    public async Task Publish_rejects_a_stale_version_and_leaves_the_revision_in_Draft()
    {
        (var layouts, var clock, var layout) = Seeded();

        PublishRevisionCommandHandler handler = new(layouts, clock, NullLogger<PublishRevisionCommandHandler>.Instance);
        var result = await handler.HandleAsync(
            new PublishRevisionCommand([Munich], layout.Id, LayoutRevisionNumber.One, Editor(), Stale),
            CancellationToken.None);

        ShouldBeStale(result.IsFailure, result.Error, layout);
        layout.Revisions.Single().State.ShouldBe(LayoutRevisionState.Draft);
    }

    [Fact]
    public async Task Archive_rejects_a_stale_version_and_leaves_the_revision_in_Draft()
    {
        (var layouts, var clock, var layout) = Seeded();

        ArchiveRevisionCommandHandler handler = new(layouts, clock, NullLogger<ArchiveRevisionCommandHandler>.Instance);
        var result = await handler.HandleAsync(
            new ArchiveRevisionCommand([Munich], layout.Id, LayoutRevisionNumber.One, Editor(), Stale),
            CancellationToken.None);

        ShouldBeStale(result.IsFailure, result.Error, layout);
        layout.Revisions.Single().State.ShouldBe(LayoutRevisionState.Draft);
    }

    [Fact]
    public async Task BranchDraft_rejects_a_stale_version_and_adds_no_revision()
    {
        (var layouts, var clock, var layout) = Seeded();
        layout.Publish(LayoutRevisionNumber.One, Editor(), clock);

        BranchDraftRevisionCommandHandler handler = new(layouts, clock, NullLogger<BranchDraftRevisionCommandHandler>.Instance);
        var result = await handler.HandleAsync(
            new BranchDraftRevisionCommand([Munich], layout.Id, Editor(), Stale),
            CancellationToken.None);

        ShouldBeStale(result.IsFailure, result.Error, layout);
        layout.Revisions.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Revert_rejects_a_stale_version_and_leaves_the_revision_Published()
    {
        (var layouts, var clock, var layout) = Seeded();
        layout.Publish(LayoutRevisionNumber.One, Editor(), clock);

        RevertRevisionCommandHandler handler = new(layouts, clock, NullLogger<RevertRevisionCommandHandler>.Instance);
        var result = await handler.HandleAsync(
            new RevertRevisionCommand([Munich], layout.Id, LayoutRevisionNumber.One, Editor(), Stale),
            CancellationToken.None);

        ShouldBeStale(result.IsFailure, result.Error, layout);
        layout.Revisions.Single().State.ShouldBe(LayoutRevisionState.Published);
    }

    [Fact]
    public async Task EditDraft_rejects_a_stale_version_and_leaves_the_tiles_untouched()
    {
        (var layouts, var clock, var layout) = Seeded();
        var originalCamera = layout.Revisions.Single().Tiles.Single().Camera.Value;

        EditDraftRevisionCommandHandler handler = new(layouts, FakeCameraFabGuard.Permissive(), clock, NullLogger<EditDraftRevisionCommandHandler>.Instance);
        var result = await handler.HandleAsync(
            new EditDraftRevisionCommand([Munich],
                layout.Id,
                LayoutRevisionNumber.One,
                GridDimensions.Cell,
                [new Tile(CameraIdentifier.From(Guid.CreateVersion7()), Option<OverlayIdentifier>.None, GridPosition.From(0, 0))],
                Stale),
            CancellationToken.None);

        ShouldBeStale(result.IsFailure, result.Error, layout);
        layout.Revisions.Single().Tiles.Single().Camera.Value.ShouldBe(originalCamera);
    }

    [Fact]
    public async Task The_matching_version_is_accepted()
    {
        (var layouts, var clock, var layout) = Seeded();

        PublishRevisionCommandHandler handler = new(layouts, clock, NullLogger<PublishRevisionCommandHandler>.Instance);
        var result = await handler.HandleAsync(
            new PublishRevisionCommand([Munich], layout.Id, LayoutRevisionNumber.One, Editor(), layout.Version),
            CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
    }

    private static void ShouldBeStale(bool isFailure, ApiError error, Layout layout)
    {
        isFailure.ShouldBeTrue();
        error.Code.ShouldBe("LAYOUT_REVISION_STALE");
        error.Message.ShouldBe(
            $"Layout '{layout.Name.Value}' has changed since version {Stale} (now {layout.Version}). Re-read it and reapply the change.");
    }

    private static OperatorIdentifier Editor() => OperatorIdentifier.From(Guid.CreateVersion7());

    private static (InMemoryLayoutRepository, FakeClock, Layout) Seeded()
    {
        InMemoryLayoutRepository layouts = new();
        FakeClock clock = new(FixedMoment);
        var layout = new LayoutBuilder().At(FixedMoment).Build();
        layouts.Add(layout);

        return (layouts, clock, layout);
    }
}
