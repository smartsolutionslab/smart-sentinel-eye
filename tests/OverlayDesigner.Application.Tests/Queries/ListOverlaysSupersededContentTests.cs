using System.Globalization;
using SmartSentinelEye.OverlayDesigner.Application.DTOs;
using SmartSentinelEye.OverlayDesigner.Application.Queries;
using SmartSentinelEye.OverlayDesigner.Application.Queries.Handlers;
using SmartSentinelEye.OverlayDesigner.Application.Tests.Fakes;
using SmartSentinelEye.OverlayDesigner.Domain.Overlay;
using SmartSentinelEye.OverlayDesigner.Domain.Tests.Overlay.Builders;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.OverlayDesigner.Application.Tests.Queries;

public class ListOverlaysSupersededContentTests
{
    private static readonly OperatorIdentifier Someone = OperatorIdentifier.From(Guid.CreateVersion7());
    private static readonly FakeClock Clock =
        new(DateTimeOffset.Parse("2026-12-27T10:00:00Z", CultureInfo.InvariantCulture));

    [Theory]
    [InlineData(null)]
    [InlineData("Draft")]
    [InlineData("Archived")]
    public async Task A_superseded_revision_is_listed_without_its_elements(string? state)
    {
        var overlay = PublishedOnce();
        overlay.Publish(overlay.BranchDraft(Someone, Clock).Number, Someone, Clock);
        overlay.BranchDraft(Someone, Clock);

        var revisions = await ListedRevisionsAsync(overlay, state);

        revisions.ShouldBe([(1, "Archived", false), (2, "Published", true), (3, "Draft", true)]);
    }

    [Fact]
    public async Task Every_open_draft_keeps_its_elements()
    {
        var overlay = PublishedOnce();
        overlay.BranchDraft(Someone, Clock);
        overlay.Revert(OverlayRevisionNumber.One, Someone, Clock);

        var revisions = await ListedRevisionsAsync(overlay, state: null);

        revisions.ShouldBe([(1, "Draft", true), (2, "Draft", true)]);
    }

    [Fact]
    public async Task A_fully_archived_chain_keeps_the_elements_of_its_newest_revision_only()
    {
        var overlay = PublishedOnce();
        var second = overlay.BranchDraft(Someone, Clock).Number;
        overlay.Publish(second, Someone, Clock);
        overlay.ArchiveRevision(second, Someone, Clock);

        var revisions = await ListedRevisionsAsync(overlay, state: null);

        revisions.ShouldBe([(1, "Archived", false), (2, "Archived", true)]);
    }

    [Fact]
    public async Task A_listed_revision_keeps_every_other_field_and_its_elements_in_paint_order()
    {
        IReadOnlyList<OverlayElement> painted =
        [
            OverlayElement.TextElement("above", 32, NormalizedPosition.From(0.1m, 0.1m), NormalizedSize.From(0.3m, 0.08m), OverlayColor.Default),
            OverlayElement.Box(NormalizedPosition.From(0.4m, 0.5m), NormalizedSize.From(0.2m, 0.25m), OverlayColor.Default),
        ];
        var overlay = new OverlayBuilder().Named("Line-1").WithLabels(painted).At(Clock.UtcNow).Build();
        overlay.Publish(OverlayRevisionNumber.One, Someone, Clock);
        InMemoryOverlayRepository repository = new();
        repository.Add(overlay);
        InMemoryOverlayQuerySource source = new(repository);

        var listed = await new ListOverlaysQueryHandler(source)
            .HandleAsync(new ListOverlaysQuery(null), CancellationToken.None);
        var single = await new GetOverlayQueryHandler(source)
            .HandleAsync(new GetOverlayQuery(overlay.Id), CancellationToken.None);

        var row = listed.Value.Chains.ShouldHaveSingleItem().Revisions.ShouldHaveSingleItem();
        var expected = single.Value.Revisions.ShouldHaveSingleItem();
        row.RevisionIdentifier.ShouldBe(expected.RevisionIdentifier);
        row.CreatedAt.ShouldBe(expected.CreatedAt);
        row.CreatedBy.ShouldBe(expected.CreatedBy);
        row.PublishedAt.ShouldBe(expected.PublishedAt);
        row.ArchivedAt.ShouldBe(expected.ArchivedAt);
        row.Elements.ShouldBe(expected.Elements);
        row.Elements!.Select(element => element.Kind).ShouldBe(["Text", "Box"]);
    }

    // The database returns the filtered elements in no particular order.
    [Fact]
    public void Elements_read_out_of_order_are_listed_in_paint_order()
    {
        static OverlayElement At(decimal x) =>
            OverlayElement.Box(NormalizedPosition.From(x, 0.1m), NormalizedSize.From(0.1m, 0.1m), OverlayColor.Default);
        var overlay = new OverlayBuilder().Named("Line-1").WithLabels([At(0.3m), At(0.1m), At(0.2m)]).Build();
        var row = OverlayMappings.ToListedOverlayRowExpression().Compile()(overlay);
        var shuffled = row with
        {
            Revisions = [.. row.Revisions.Select(revision => revision with { Elements = [.. revision.Elements.Reverse()] })],
        };

        var listed = OverlayMappings.ToListedOverlayDto(shuffled).Revisions.ShouldHaveSingleItem();

        listed.Elements!.Select(element => element.NormalizedX).ShouldBe([0.3m, 0.1m, 0.2m]);
    }

    private static Overlay PublishedOnce()
    {
        var overlay = new OverlayBuilder()
            .Named("Line-1")
            .WithLabel(OverlayElement.TextElement("Hello", 32, NormalizedPosition.From(0.1m, 0.1m), NormalizedSize.From(0.3m, 0.08m), OverlayColor.Default))
            .At(Clock.UtcNow)
            .Build();
        overlay.Publish(OverlayRevisionNumber.One, Someone, Clock);
        return overlay;
    }

    private static async Task<List<(int Number, string State, bool HasElements)>> ListedRevisionsAsync(
        Overlay overlay,
        string? state)
    {
        InMemoryOverlayRepository repository = new();
        repository.Add(overlay);
        var filter = state is null ? null : OverlayRevisionState.From(state);

        var result = await new ListOverlaysQueryHandler(new InMemoryOverlayQuerySource(repository))
            .HandleAsync(new ListOverlaysQuery(filter), CancellationToken.None);

        return
        [
            .. result.Value.Chains.ShouldHaveSingleItem().Revisions
                .Select(revision => (revision.RevisionNumber, revision.State, revision.Elements is { Count: > 0 })),
        ];
    }
}
