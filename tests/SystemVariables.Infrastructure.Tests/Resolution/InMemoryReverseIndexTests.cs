using SmartSentinelEye.SystemVariables.Infrastructure.Resolution;

namespace SmartSentinelEye.SystemVariables.Infrastructure.Tests.Resolution;

/// <summary>
/// The shipped reverse index, tested directly (spec 014 T003, closes #461).
///
/// <para>
/// Until now the only <c>InMemoryReverseIndex</c> under <c>tests/</c> was a
/// hand-written double in the Application test project, and nothing referenced
/// the class that actually runs. Two implementations kept in step by hand is
/// how the one that ships quietly diverges — the same finding the #1299 review
/// raised against <c>InMemoryRuleCache</c>.
/// </para>
///
/// <para>
/// This exists before spec 014 changes the key (T033). Adding the fab first
/// and the tests afterwards would mean asserting "the fab keying works"
/// against a copy the change also has to be applied to.
/// </para>
/// </summary>
public class InMemoryReverseIndexTests
{
    private static string Label(params string[] names) =>
        string.Join(" and ", names.Select(name => $"{{{{{name}}}}}"));

    // ---- lookup ----

    [Fact]
    public void An_overlay_is_found_by_every_variable_its_label_references()
    {
        InMemoryReverseIndex index = new();
        var overlay = Guid.CreateVersion7();

        index.UpsertOverlayReferences(overlay, 1, [Label("oeeLine1", "cycleTime")]);

        index.LookupOverlays("oeeLine1").ShouldBe([overlay]);
        index.LookupOverlays("cycleTime").ShouldBe([overlay]);
    }

    [Fact]
    public void A_variable_nothing_references_returns_empty_rather_than_throwing()
    {
        InMemoryReverseIndex index = new();

        index.LookupOverlays("neverReferenced").ShouldBeEmpty();
    }

    [Fact]
    public void Several_overlays_referencing_one_variable_are_all_returned()
    {
        InMemoryReverseIndex index = new();
        var first = Guid.CreateVersion7();
        var second = Guid.CreateVersion7();

        index.UpsertOverlayReferences(first, 1, [Label("oeeLine1")]);
        index.UpsertOverlayReferences(second, 1, [Label("oeeLine1")]);

        index.LookupOverlays("oeeLine1").ShouldBe([first, second], ignoreOrder: true);
    }

    // ---- re-publishing ----

    [Fact]
    public void Re_publishing_with_a_different_variable_drops_the_old_reference()
    {
        // The case a naive "add what is referenced" implementation gets wrong:
        // the overlay no longer mentions oeeLine1, so a change to oeeLine1 must
        // stop reaching it. Leaving the stale entry means the screen updates
        // for a variable it no longer shows.
        InMemoryReverseIndex index = new();
        var overlay = Guid.CreateVersion7();

        index.UpsertOverlayReferences(overlay, 1, [Label("oeeLine1")]);
        index.UpsertOverlayReferences(overlay, 1, [Label("cycleTime")]);

        index.LookupOverlays("oeeLine1").ShouldBeEmpty();
        index.LookupOverlays("cycleTime").ShouldBe([overlay]);
    }

    [Fact]
    public void Re_publishing_does_not_duplicate_an_overlay_against_the_same_variable()
    {
        InMemoryReverseIndex index = new();
        var overlay = Guid.CreateVersion7();

        index.UpsertOverlayReferences(overlay, 1, [Label("oeeLine1")]);
        index.UpsertOverlayReferences(overlay, 1, [Label("oeeLine1")]);

        index.LookupOverlays("oeeLine1").Count.ShouldBe(1);
    }

    [Fact]
    public void Re_publishing_one_overlay_leaves_another_referencing_the_same_variable()
    {
        InMemoryReverseIndex index = new();
        var kept = Guid.CreateVersion7();
        var changed = Guid.CreateVersion7();

        index.UpsertOverlayReferences(kept, 1, [Label("oeeLine1")]);
        index.UpsertOverlayReferences(changed, 1, [Label("oeeLine1")]);
        index.UpsertOverlayReferences(changed, 1, [Label("cycleTime")]);

        index.LookupOverlays("oeeLine1").ShouldBe([kept]);
    }

    // ---- removal ----

    [Fact]
    public void Removing_an_overlay_removes_it_from_every_variable_and_from_the_label_store()
    {
        InMemoryReverseIndex index = new();
        var overlay = Guid.CreateVersion7();
        index.UpsertOverlayReferences(overlay, 1, [Label("oeeLine1", "cycleTime")]);

        index.TryRemoveOverlay(overlay, 1);

        index.LookupOverlays("oeeLine1").ShouldBeEmpty();
        index.LookupOverlays("cycleTime").ShouldBeEmpty();
        index.LookupLabelTexts(overlay).ShouldBeNull();
        index.AllOverlays().ShouldNotContain(overlay);
    }

    [Fact]
    public void Removing_an_overlay_that_was_never_indexed_is_a_no_op()
    {
        InMemoryReverseIndex index = new();
        var present = Guid.CreateVersion7();
        index.UpsertOverlayReferences(present, 1, [Label("oeeLine1")]);

        index.TryRemoveOverlay(Guid.CreateVersion7(), 1);

        index.LookupOverlays("oeeLine1").ShouldBe([present]);
    }

    // ---- label text ----

    [Fact]
    public void The_label_text_round_trips_and_the_latest_wins()
    {
        InMemoryReverseIndex index = new();
        var overlay = Guid.CreateVersion7();

        index.UpsertOverlayReferences(overlay, 1, ["first {{oeeLine1}}"]);
        index.UpsertOverlayReferences(overlay, 1, ["second {{cycleTime}}"]);

        index.LookupLabelTexts(overlay).ShouldHaveSingleItem().ShouldBe("second {{cycleTime}}");
    }

    [Fact]
    public void An_unknown_overlay_has_no_label_text()
    {
        new InMemoryReverseIndex().LookupLabelTexts(Guid.CreateVersion7()).ShouldBeNull();
    }

    /// <summary>
    /// Spec 150 (#2345): the key stays per-overlay; only the cached value
    /// widens from one string to a list. Every label's text is cached, in
    /// order, and a variable referenced by only the second label is still
    /// found.
    /// </summary>
    [Fact]
    public void Multiple_labels_are_cached_in_order_and_register_the_union_of_their_placeholders()
    {
        InMemoryReverseIndex index = new();
        var overlay = Guid.CreateVersion7();

        index.UpsertOverlayReferences(overlay, 1, ["Line 1", "OEE: {{oeeLine1}}%", "{{cycleTime}}s"]);

        var texts = index.LookupLabelTexts(overlay);
        texts!.Count.ShouldBe(3);
        texts[0].ShouldBe("Line 1");
        texts[1].ShouldBe("OEE: {{oeeLine1}}%");
        texts[2].ShouldBe("{{cycleTime}}s");
        index.LookupOverlays("oeeLine1").ShouldBe([overlay]);
        index.LookupOverlays("cycleTime").ShouldBe([overlay]);
    }

    [Fact]
    public void A_label_referencing_nothing_is_still_indexed_as_an_overlay()
    {
        // It has no variables, so it appears in no lookup — but it exists, and
        // AllOverlays is what the seeder reconciles against.
        InMemoryReverseIndex index = new();
        var overlay = Guid.CreateVersion7();

        index.UpsertOverlayReferences(overlay, 1, ["no placeholders here"]);

        index.AllOverlays().ShouldBe([overlay]);
        index.LookupLabelTexts(overlay).ShouldHaveSingleItem().ShouldBe("no placeholders here");
    }

    // ---- concurrency ----

    [Fact]
    public async Task Concurrent_upserts_and_lookups_do_not_corrupt_the_index()
    {
        // The index is a process-wide singleton read on the resolution path
        // while overlay publishes write to it. The per-value `lock` inside the
        // implementation is what makes that safe, and nothing else asserts it.
        InMemoryReverseIndex index = new();
        Guid[] overlays = [.. Enumerable.Range(0, 40).Select(_ => Guid.CreateVersion7())];

        await Task.WhenAll(overlays.Select(overlay => Task.Run(() =>
        {
            index.UpsertOverlayReferences(overlay, 1, [Label("shared")]);
            index.LookupOverlays("shared");
        })));

        index.LookupOverlays("shared").ShouldBe(overlays, ignoreOrder: true);
        index.AllOverlays().Count.ShouldBe(overlays.Length);
    }

    [Fact]
    public async Task Concurrent_removal_while_reading_leaves_a_consistent_view()
    {
        InMemoryReverseIndex index = new();
        Guid[] overlays = [.. Enumerable.Range(0, 40).Select(_ => Guid.CreateVersion7())];
        foreach (var overlay in overlays)
        {
            index.UpsertOverlayReferences(overlay, 1, [Label("shared")]);
        }

        await Task.WhenAll(overlays.Select(overlay => Task.Run(() =>
        {
            index.LookupOverlays("shared");
            index.TryRemoveOverlay(overlay, 1);
        })));

        index.LookupOverlays("shared").ShouldBeEmpty();
        index.AllOverlays().ShouldBeEmpty();
    }

    // ---- seeding from a listing (spec 465, FR-006) ----

    [Fact]
    public void Seeding_an_overlay_no_event_has_touched_indexes_it()
    {
        InMemoryReverseIndex index = new();
        var overlay = Guid.CreateVersion7();

        var applied = index.TrySeedOverlayReferences(overlay, [Label("oeeLine1")]);

        applied.ShouldBeTrue();
        index.LookupOverlays("oeeLine1").ShouldBe([overlay]);
        index.LookupLabelTexts(overlay).ShouldBe([Label("oeeLine1")]);
    }

    [Fact]
    public void Seeding_an_overlay_an_event_removed_is_refused_and_it_stays_absent()
    {
        InMemoryReverseIndex index = new();
        var overlay = Guid.CreateVersion7();
        index.TryRemoveOverlay(overlay, 1);

        var applied = index.TrySeedOverlayReferences(overlay, [Label("oeeLine1")]);

        applied.ShouldBeFalse();
        index.LookupLabelTexts(overlay).ShouldBeNull();
        index.LookupOverlays("oeeLine1").ShouldBeEmpty();
        index.AllOverlays().ShouldBeEmpty();
    }

    [Fact]
    public void Seeding_an_overlay_an_event_upserted_is_refused_and_the_event_text_is_kept()
    {
        InMemoryReverseIndex index = new();
        var overlay = Guid.CreateVersion7();
        index.UpsertOverlayReferences(overlay, 1, [Label("fromEvent")]);

        var applied = index.TrySeedOverlayReferences(overlay, [Label("fromListing")]);

        applied.ShouldBeFalse();
        index.LookupLabelTexts(overlay).ShouldBe([Label("fromEvent")]);
        index.LookupOverlays("fromEvent").ShouldBe([overlay]);
        index.LookupOverlays("fromListing").ShouldBeEmpty();
    }

    [Fact]
    public void An_event_after_the_seed_overwrites_the_seeded_text()
    {
        InMemoryReverseIndex index = new();
        var overlay = Guid.CreateVersion7();
        index.TrySeedOverlayReferences(overlay, [Label("seeded")]).ShouldBeTrue();

        index.UpsertOverlayReferences(overlay, 1, [Label("republished")]);

        index.LookupLabelTexts(overlay).ShouldBe([Label("republished")]);
        index.LookupOverlays("seeded").ShouldBeEmpty();
        index.LookupOverlays("republished").ShouldBe([overlay]);
    }

    [Fact]
    public void An_archive_event_after_the_seed_removes_the_seeded_overlay()
    {
        InMemoryReverseIndex index = new();
        var overlay = Guid.CreateVersion7();
        index.TrySeedOverlayReferences(overlay, [Label("seeded")]).ShouldBeTrue();

        index.TryRemoveOverlay(overlay, 1);

        index.LookupLabelTexts(overlay).ShouldBeNull();
        index.LookupOverlays("seeded").ShouldBeEmpty();
    }

    [Fact]
    public void A_superseded_revisions_archive_does_not_remove_an_overlay_the_seed_loaded_at_a_later_one()
    {
        InMemoryReverseIndex index = new();
        var overlay = Guid.CreateVersion7();
        index.TrySeedOverlayReferences(overlay, [Label("seeded")], revisionNumber: 2).ShouldBeTrue();

        index.TryRemoveOverlay(overlay, 1).ShouldBeFalse();
        index.LookupOverlays("seeded").ShouldBe([overlay]);

        index.TryRemoveOverlay(overlay, 2).ShouldBeTrue();
        index.LookupOverlays("seeded").ShouldBeEmpty();
    }

    [Fact]
    public void A_superseded_revisions_archive_handled_before_the_seed_does_not_keep_the_later_revision_out()
    {
        InMemoryReverseIndex index = new();
        var overlay = Guid.CreateVersion7();
        index.TryRemoveOverlay(overlay, 1);

        index.TrySeedOverlayReferences(overlay, [Label("seeded")], revisionNumber: 2).ShouldBeTrue();

        index.LookupOverlays("seeded").ShouldBe([overlay]);
    }

    [Fact]
    public void An_archive_handled_before_the_seed_keeps_the_revision_it_names_out()
    {
        InMemoryReverseIndex index = new();
        var overlay = Guid.CreateVersion7();
        index.TryRemoveOverlay(overlay, 1);
        index.TryRemoveOverlay(overlay, 2);

        index.TrySeedOverlayReferences(overlay, [Label("seeded")], revisionNumber: 2).ShouldBeFalse();
        index.TrySeedOverlayReferences(overlay, [Label("seeded")], revisionNumber: 1).ShouldBeFalse();

        index.AllOverlays().ShouldBeEmpty();
    }

    // ---- an archive names its revision ----

    [Fact]
    public void An_archive_of_the_superseded_revision_after_the_new_publish_leaves_the_overlay_indexed()
    {
        InMemoryReverseIndex index = new();
        var overlay = Guid.CreateVersion7();
        index.UpsertOverlayReferences(overlay, 2, [Label("oeeLine1")]);

        var removed = index.TryRemoveOverlay(overlay, 1);

        index.LookupOverlays("oeeLine1").ShouldBe([overlay]);
        index.LookupLabelTexts(overlay).ShouldBe([Label("oeeLine1")]);
        removed.ShouldBeFalse();
    }

    [Fact]
    public void A_late_copy_of_an_archive_does_not_remove_the_revision_published_after_it()
    {
        InMemoryReverseIndex index = new();
        var overlay = Guid.CreateVersion7();
        index.UpsertOverlayReferences(overlay, 1, [Label("first")]);
        index.TryRemoveOverlay(overlay, 1);
        index.UpsertOverlayReferences(overlay, 2, [Label("second")]);

        index.TryRemoveOverlay(overlay, 1);

        index.LookupLabelTexts(overlay).ShouldBe([Label("second")]);
        index.LookupOverlays("second").ShouldBe([overlay]);
    }

    [Fact]
    public void An_archive_of_a_higher_revision_handled_after_a_lower_one_was_published_over_it_leaves_the_overlay_indexed()
    {
        InMemoryReverseIndex index = new();
        var overlay = Guid.CreateVersion7();
        index.UpsertOverlayReferences(overlay, 3, [Label("three")]);
        index.UpsertOverlayReferences(overlay, 1, [Label("one")]);

        var removed = index.TryRemoveOverlay(overlay, 3);

        index.LookupOverlays("one").ShouldBe([overlay]);
        removed.ShouldBeFalse();
    }

    [Fact]
    public void An_archive_of_the_revision_the_index_holds_removes_the_overlay()
    {
        InMemoryReverseIndex index = new();
        var overlay = Guid.CreateVersion7();
        index.UpsertOverlayReferences(overlay, 2, [Label("oeeLine1")]);

        var removed = index.TryRemoveOverlay(overlay, 2);

        removed.ShouldBeTrue();
        index.LookupOverlays("oeeLine1").ShouldBeEmpty();
        index.LookupLabelTexts(overlay).ShouldBeNull();
        index.AllOverlays().ShouldNotContain(overlay);
    }

    [Fact]
    public void An_archive_of_a_lower_revision_published_after_a_higher_one_removes_it()
    {
        InMemoryReverseIndex index = new();
        var overlay = Guid.CreateVersion7();
        index.UpsertOverlayReferences(overlay, 3, [Label("three")]);
        index.UpsertOverlayReferences(overlay, 1, [Label("one")]);

        index.TryRemoveOverlay(overlay, 1);

        index.LookupLabelTexts(overlay).ShouldBeNull();
        index.LookupOverlays("one").ShouldBeEmpty();
        index.LookupOverlays("three").ShouldBeEmpty();
    }

    [Fact]
    public void A_lower_numbered_publish_after_the_archive_of_a_higher_one_is_indexed()
    {
        InMemoryReverseIndex index = new();
        var overlay = Guid.CreateVersion7();
        index.UpsertOverlayReferences(overlay, 3, [Label("three")]);
        index.TryRemoveOverlay(overlay, 3);

        index.UpsertOverlayReferences(overlay, 1, [Label("one")]);

        index.LookupOverlays("one").ShouldBe([overlay]);
        index.LookupLabelTexts(overlay).ShouldBe([Label("one")]);
    }

    [Fact]
    public void An_archive_of_an_overlay_the_index_does_not_hold_is_applied()
    {
        InMemoryReverseIndex index = new();
        var present = Guid.CreateVersion7();
        var absent = Guid.CreateVersion7();
        index.UpsertOverlayReferences(present, 1, [Label("oeeLine1")]);

        var removed = index.TryRemoveOverlay(absent, 1);

        removed.ShouldBeTrue();
        index.LookupOverlays("oeeLine1").ShouldBe([present]);
    }

    [Fact]
    public void A_removal_forgets_the_recorded_revision()
    {
        InMemoryReverseIndex index = new();
        var overlay = Guid.CreateVersion7();
        index.UpsertOverlayReferences(overlay, 1, [Label("oee")]);
        index.TryRemoveOverlay(overlay, 1).ShouldBeTrue();

        index.TryRemoveOverlay(overlay, 2).ShouldBeTrue();
    }
}
