using System.Globalization;
using SmartSentinelEye.OverlayDesigner.Domain.Overlay;
using SmartSentinelEye.OverlayDesigner.Domain.Overlay.Events;
using SmartSentinelEye.OverlayDesigner.Domain.Tests.Overlay.Builders;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.OverlayDesigner.Domain.Tests.Overlay;

public class OverlayRevisionStateMachineTests
{
    private static readonly DateTimeOffset FixedMoment =
        DateTimeOffset.Parse("2026-05-27T10:00:00Z", CultureInfo.InvariantCulture);

    [Fact]
    public void Draft_to_Published_is_allowed_and_raises_OverlayRevisionPublished()
    {
        var overlay = new OverlayBuilder().Build();
        var by = OperatorIdentifier.From(Guid.CreateVersion7());

        overlay.Publish(OverlayRevisionNumber.One, by, new OverlayBuilder.TestClock(FixedMoment));

        overlay.Revisions.Single().State.ShouldBe(OverlayRevisionState.Published);
        overlay.PendingEvents.OfType<OverlayRevisionPublishedDomainEvent>().ShouldHaveSingleItem();
    }

    [Fact]
    public void Draft_to_Archived_is_allowed_and_raises_no_event()
    {
        var overlay = new OverlayBuilder().Build();
        var by = OperatorIdentifier.From(Guid.CreateVersion7());

        overlay.ArchiveRevision(OverlayRevisionNumber.One, by, new OverlayBuilder.TestClock(FixedMoment));

        overlay.Revisions.Single().State.ShouldBe(OverlayRevisionState.Archived);
        // Drafts aren't observable to kiosks, so archiving one doesn't push.
        overlay.PendingEvents.ShouldBeEmpty();
    }

    [Fact]
    public void Published_to_Draft_via_Revert_raises_Archived_for_kiosks()
    {
        var overlay = new OverlayBuilder().Build();
        var by = OperatorIdentifier.From(Guid.CreateVersion7());
        IClock clock = new OverlayBuilder.TestClock(FixedMoment);
        overlay.Publish(OverlayRevisionNumber.One, by, clock);
        overlay.ClearPendingEvents();

        overlay.Revert(OverlayRevisionNumber.One, by, clock);

        overlay.Revisions.Single().State.ShouldBe(OverlayRevisionState.Draft);
        overlay.PendingEvents.OfType<OverlayRevisionArchivedDomainEvent>().ShouldHaveSingleItem();
    }

    [Fact]
    public void Published_to_Archived_via_ArchiveRevision_raises_Archived()
    {
        var overlay = new OverlayBuilder().Build();
        var by = OperatorIdentifier.From(Guid.CreateVersion7());
        IClock clock = new OverlayBuilder.TestClock(FixedMoment);
        overlay.Publish(OverlayRevisionNumber.One, by, clock);
        overlay.ClearPendingEvents();

        overlay.ArchiveRevision(OverlayRevisionNumber.One, by, clock);

        overlay.Revisions.Single().State.ShouldBe(OverlayRevisionState.Archived);
        overlay.PendingEvents.OfType<OverlayRevisionArchivedDomainEvent>().ShouldHaveSingleItem();
    }

    [Fact]
    public void Archived_to_anything_else_is_forbidden()
    {
        var overlay = new OverlayBuilder().Build();
        var by = OperatorIdentifier.From(Guid.CreateVersion7());
        IClock clock = new OverlayBuilder.TestClock(FixedMoment);
        overlay.ArchiveRevision(OverlayRevisionNumber.One, by, clock);

        Action publish = () => overlay.Publish(OverlayRevisionNumber.One, by, clock);
        publish.ShouldThrow<InvalidOperationException>();
    }

    [Fact]
    public void Re_archiving_an_Archived_revision_is_idempotent_and_silent()
    {
        var overlay = new OverlayBuilder().Build();
        var by = OperatorIdentifier.From(Guid.CreateVersion7());
        IClock clock = new OverlayBuilder.TestClock(FixedMoment);
        overlay.ArchiveRevision(OverlayRevisionNumber.One, by, clock);
        overlay.ClearPendingEvents();

        overlay.ArchiveRevision(OverlayRevisionNumber.One, by, clock);

        overlay.Revisions.Single().State.ShouldBe(OverlayRevisionState.Archived);
        overlay.PendingEvents.ShouldBeEmpty();
    }

    [Fact]
    public void Every_publication_of_a_chain_gets_its_own_number_and_its_archive_names_it()
    {
        var overlay = new OverlayBuilder().Build();
        var by = OperatorIdentifier.From(Guid.CreateVersion7());
        IClock clock = new OverlayBuilder.TestClock(FixedMoment);
        overlay.Publish(OverlayRevisionNumber.One, by, clock);
        overlay.Revert(OverlayRevisionNumber.One, by, clock);
        overlay.Publish(OverlayRevisionNumber.One, by, clock);
        var second = overlay.BranchDraft(by, clock);
        overlay.Publish(second.Number, by, clock);

        overlay.PendingEvents.OfType<OverlayRevisionPublishedDomainEvent>()
            .Select(published => published.Publication.Value).ShouldBe([1, 2, 3]);
        overlay.PendingEvents.OfType<OverlayRevisionArchivedDomainEvent>()
            .Select(archived => archived.Publication!.Value.Value).ShouldBe([1, 2]);
    }

    [Fact]
    public void Editing_a_Published_revision_in_place_throws()
    {
        var overlay = new OverlayBuilder().Build();
        var by = OperatorIdentifier.From(Guid.CreateVersion7());
        IClock clock = new OverlayBuilder.TestClock(FixedMoment);
        overlay.Publish(OverlayRevisionNumber.One, by, clock);

        var newLabel = OverlayElement.TextElement("Different", 20, NormalizedPosition.From(0.1m, 0.1m), NormalizedSize.From(0.2m, 0.2m), OverlayColor.Default);
        Action act = () => overlay.EditDraft(OverlayRevisionNumber.One, [newLabel], clock);
        act.ShouldThrow<InvalidOperationException>();
    }
}
