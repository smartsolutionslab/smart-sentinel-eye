using System.Globalization;
using SmartSentinelEye.LayoutComposition.Application.Queries;
using SmartSentinelEye.LayoutComposition.Application.Queries.Handlers;
using SmartSentinelEye.LayoutComposition.Application.Tests.Fakes;
using SmartSentinelEye.LayoutComposition.Domain.Tests.Layout.Builders;

namespace SmartSentinelEye.LayoutComposition.Application.Tests.Queries;

public class ListLayoutsSupersededContentTests
{
    private static readonly FabIdentifier Munich = FabIdentifier.From("munich");
    private static readonly OperatorIdentifier Someone = OperatorIdentifier.From(Guid.CreateVersion7());
    private static readonly FakeClock Clock =
        new(DateTimeOffset.Parse("2026-12-27T10:00:00Z", CultureInfo.InvariantCulture));

    [Theory]
    [InlineData(null)]
    [InlineData("Draft")]
    [InlineData("Archived")]
    public async Task A_superseded_revision_is_listed_without_its_tiles(string? state)
    {
        var layout = PublishedOnce();
        layout.Publish(layout.BranchDraft(Someone, Clock).Number, Someone, Clock);
        layout.BranchDraft(Someone, Clock);

        var revisions = await ListedRevisionsAsync(layout, state);

        revisions.ShouldBe([(1, "Archived", false), (2, "Published", true), (3, "Draft", true)]);
    }

    [Fact]
    public async Task Every_open_draft_keeps_its_tiles()
    {
        var layout = PublishedOnce();
        layout.BranchDraft(Someone, Clock);
        layout.Revert(LayoutRevisionNumber.One, Someone, Clock);

        var revisions = await ListedRevisionsAsync(layout, state: null);

        revisions.ShouldBe([(1, "Draft", true), (2, "Draft", true)]);
    }

    [Fact]
    public async Task A_fully_archived_chain_keeps_the_tiles_of_its_newest_revision_only()
    {
        var layout = PublishedOnce();
        var second = layout.BranchDraft(Someone, Clock).Number;
        layout.Publish(second, Someone, Clock);
        layout.ArchiveRevision(second, Someone, Clock);

        var revisions = await ListedRevisionsAsync(layout, state: null);

        revisions.ShouldBe([(1, "Archived", false), (2, "Archived", true)]);
    }

    private static Layout PublishedOnce()
    {
        var layout = new LayoutBuilder().WithFab(Munich).Named("Line-1").At(Clock.UtcNow).Build();
        layout.Publish(LayoutRevisionNumber.One, Someone, Clock);
        return layout;
    }

    private static async Task<List<(int Number, string State, bool HasTiles)>> ListedRevisionsAsync(
        Layout layout,
        string? state)
    {
        InMemoryLayoutRepository repository = new();
        repository.Add(layout);
        var filter = state is null ? null : LayoutRevisionState.From(state);

        var result = await new ListLayoutsQueryHandler(new InMemoryLayoutQuerySource(repository))
            .HandleAsync(new ListLayoutsQuery([Munich], filter), CancellationToken.None);

        return
        [
            .. result.Value.Chains.ShouldHaveSingleItem().Revisions
                .Select(revision => (revision.RevisionNumber, revision.State, revision.Tiles is { Count: > 0 })),
        ];
    }
}
