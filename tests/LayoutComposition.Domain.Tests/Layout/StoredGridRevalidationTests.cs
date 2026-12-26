using SmartSentinelEye.LayoutComposition.Domain.Layout;
using SmartSentinelEye.LayoutComposition.Domain.Tests.Layout.Builders;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.LayoutComposition.Domain.Tests.Layout;

public class StoredGridRevalidationTests
{
    private static readonly DateTimeOffset FixedMoment = DateTimeOffset.Parse(
        "2026-05-26T10:00:00Z",
        System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public void Publish_refuses_a_draft_whose_stored_grid_overflows_the_cell_cap()
    {
        var layout = new LayoutBuilder().Build();
        var draft = layout.Revisions.Single();
        StoreGridAsPersistenceWould(draft, new GridDimensions(65536, 65536));
        var by = OperatorIdentifier.From(Guid.CreateVersion7());

        Should.Throw<InvalidOperationException>(
            () => layout.Publish(LayoutRevisionNumber.One, by, new LayoutBuilder.TestClock(FixedMoment)));

        draft.State.ShouldBe(LayoutRevisionState.Draft);
        layout.PendingEvents.ShouldBeEmpty();
    }

    [Fact]
    public void BranchDraft_refuses_a_published_revision_whose_stored_grid_overflows_the_cell_cap()
    {
        var layout = new LayoutBuilder().Build();
        var by = OperatorIdentifier.From(Guid.CreateVersion7());
        var clock = new LayoutBuilder.TestClock(FixedMoment);
        layout.Publish(LayoutRevisionNumber.One, by, clock);
        StoreGridAsPersistenceWould(layout.Revisions.Single(), new GridDimensions(2, int.MaxValue));

        Should.Throw<InvalidOperationException>(() => layout.BranchDraft(by, clock));

        layout.Revisions.Count.ShouldBe(1);
    }

    [Fact]
    public void BranchDraft_refuses_a_fully_archived_chain_whose_stored_grid_overflows_the_cell_cap()
    {
        var layout = new LayoutBuilder().Build();
        var by = OperatorIdentifier.From(Guid.CreateVersion7());
        var clock = new LayoutBuilder.TestClock(FixedMoment);
        layout.ArchiveRevision(LayoutRevisionNumber.One, by, clock);
        StoreGridAsPersistenceWould(layout.Revisions.Single(), new GridDimensions(65536, 65536));

        Should.Throw<InvalidOperationException>(() => layout.BranchDraft(by, clock));

        layout.Revisions.Count.ShouldBe(1);
    }

    [Fact]
    public void BranchBaseGridViolation_names_the_overflow_of_the_revision_a_branch_would_copy()
    {
        var layout = new LayoutBuilder().Build();
        var by = OperatorIdentifier.From(Guid.CreateVersion7());
        layout.Publish(LayoutRevisionNumber.One, by, new LayoutBuilder.TestClock(FixedMoment));

        layout.BranchBaseGridViolation().HasValue.ShouldBeFalse();

        StoreGridAsPersistenceWould(layout.Revisions.Single(), new GridDimensions(65536, 65536));

        layout.BranchBaseGridViolation().ShouldBe(Option<GridViolation>.Some(GridViolation.TooLarge));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    [InlineData(-1, -1)]
    public void ValidateGrid_refuses_a_tile_whose_span_is_below_one(int rows, int cols)
    {
        var tile = new Tile(
            CameraIdentifier.From(Guid.CreateVersion7()),
            Option<OverlayIdentifier>.None,
            GridPosition.From(0, 0),
            new TileSpan(rows, cols));

        Domain.Layout.Layout.ValidateGrid(new GridDimensions(2, 2), [tile])
            .ShouldBe(Option<GridViolation>.Some(GridViolation.OutOfBounds));
    }

    // EF rehydrates Revision.Grid through the record constructor and the private setter, never From,
    // so a row written before the cap held comes back exactly like this.
    private static void StoreGridAsPersistenceWould(Revision revision, GridDimensions grid) =>
        typeof(Revision).GetProperty(nameof(Revision.Grid))!.SetValue(revision, grid);
}
