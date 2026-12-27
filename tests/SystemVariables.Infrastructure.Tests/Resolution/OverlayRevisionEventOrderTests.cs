using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SmartSentinelEye.Shared.Contracts;
using SmartSentinelEye.Shared.Contracts.OverlayDesigner;
using SmartSentinelEye.SystemVariables.Application.EventHandlers;
using SmartSentinelEye.SystemVariables.Infrastructure.Resolution;
using SmartSentinelEye.SystemVariables.Infrastructure.Tests.Fakes;

namespace SmartSentinelEye.SystemVariables.Infrastructure.Tests.Resolution;

/// <summary>
/// The two overlay revision handlers over the shipped index, fed in the orders
/// the two independently drained queues can deliver them.
/// </summary>
public class OverlayRevisionEventOrderTests
{
    private static readonly EventMetadata TestMetadata = new(
        Guid.Parse("00000000-0000-0000-0000-0000000000aa"),
        DateTimeOffset.Parse("2026-05-29T08:00:00Z", CultureInfo.InvariantCulture),
        null,
        null);

    private readonly InMemoryReverseIndex index = new();
    private readonly OverlayRevisionPublishedV3Handler publishedHandler;
    private readonly OverlayRevisionArchivedV1Handler archivedHandler;

    public OverlayRevisionEventOrderTests()
    {
        publishedHandler = new(index, NullLogger<OverlayRevisionPublishedV3Handler>.Instance);
        archivedHandler = new(index, NullLogger<OverlayRevisionArchivedV1Handler>.Instance);
    }

    private Task Publish(Guid overlay, int revision, string text, int? publication = null)
    {
        OverlayRevisionPublishedV3 message = new(
            overlay,
            revision,
            "Line",
            [new OverlayElementV3("Text", "#FFFFFFD9", 0.1m, 0.1m, 0.3m, 0.08m, text, 32)],
            DateTimeOffset.UtcNow,
            Guid.CreateVersion7(),
            Metadata: TestMetadata,
            Publication: publication ?? revision);
        return publishedHandler.Handle(message);
    }

    private Task Archive(Guid overlay, int revision, int? publication = null)
    {
        OverlayRevisionArchivedV1 message = new(
            overlay,
            revision,
            DateTimeOffset.UtcNow,
            Guid.CreateVersion7(),
            TestMetadata,
            Publication: publication ?? revision);
        return archivedHandler.Handle(message);
    }

    [Fact]
    public async Task A_republish_whose_archive_is_handled_after_its_publish_keeps_the_overlay_indexed()
    {
        var overlay = Guid.CreateVersion7();

        await Publish(overlay, 1, "OEE {{oee}}");
        await Publish(overlay, 2, "OEE now {{oee}}");
        await Archive(overlay, 1);

        index.LookupOverlays("oee").ShouldBe([overlay]);
        index.LookupLabelTexts(overlay).ShouldBe(["OEE now {{oee}}"]);
    }

    [Fact]
    public async Task An_archive_of_the_published_revision_removes_the_overlay()
    {
        var overlay = Guid.CreateVersion7();

        await Publish(overlay, 2, "OEE {{oee}}");
        await Archive(overlay, 2);

        index.LookupOverlays("oee").ShouldBeEmpty();
        index.LookupLabelTexts(overlay).ShouldBeNull();
    }

    [Fact]
    public async Task A_republish_handled_in_domain_order_ends_on_the_new_revision()
    {
        var overlay = Guid.CreateVersion7();

        await Publish(overlay, 1, "OEE {{oee}}");
        await Archive(overlay, 1);
        await Publish(overlay, 2, "OEE now {{oee}}");

        index.LookupOverlays("oee").ShouldBe([overlay]);
        index.LookupLabelTexts(overlay).ShouldBe(["OEE now {{oee}}"]);
    }

    [Fact]
    public async Task A_publish_handled_after_its_own_archive_does_not_bring_the_overlay_back()
    {
        var overlay = Guid.CreateVersion7();

        await Archive(overlay, 1);
        await Publish(overlay, 1, "OEE {{oee}}");

        index.LookupOverlays("oee").ShouldBeEmpty();
        index.LookupLabelTexts(overlay).ShouldBeNull();
    }

    [Fact]
    public async Task A_late_copy_of_an_older_publish_does_not_replace_the_newer_text()
    {
        var overlay = Guid.CreateVersion7();

        await Publish(overlay, 1, "OEE {{oee}}");
        await Publish(overlay, 2, "OEE now {{oee}}");
        await Publish(overlay, 1, "OEE {{oee}}");

        index.LookupLabelTexts(overlay).ShouldBe(["OEE now {{oee}}"]);
    }

    [Fact]
    public async Task A_revision_reverted_and_published_again_survives_a_late_copy_of_its_first_archive()
    {
        var overlay = Guid.CreateVersion7();

        await Publish(overlay, 1, "first {{oee}}", publication: 1);
        await Publish(overlay, 1, "again {{oee}}", publication: 2);
        await Archive(overlay, 1, publication: 1);

        index.LookupLabelTexts(overlay).ShouldBe(["again {{oee}}"]);
    }

    [Fact]
    public async Task A_lower_revision_published_later_replaces_a_higher_one()
    {
        var overlay = Guid.CreateVersion7();

        await Publish(overlay, 3, "three {{three}}", publication: 1);
        await Publish(overlay, 1, "one {{one}}", publication: 2);
        await Archive(overlay, 3, publication: 1);

        index.LookupOverlays("one").ShouldBe([overlay]);
        index.LookupOverlays("three").ShouldBeEmpty();
    }

    [Fact]
    public async Task An_older_publish_redelivered_before_the_seed_yields_to_the_listing()
    {
        var overlay = Guid.CreateVersion7();

        await Publish(overlay, 1, "OEE {{oee}}");
        index.TrySeedOverlayReferences(overlay, ["OEE now {{oee}}"], 2);

        index.LookupLabelTexts(overlay).ShouldBe(["OEE now {{oee}}"]);
    }

    [Fact]
    public async Task A_late_publish_is_logged_as_ignored_and_not_as_upserted()
    {
        var overlay = Guid.CreateVersion7();
        CapturingLogger<OverlayRevisionPublishedV3Handler> logger = new();
        OverlayRevisionPublishedV3Handler capturingHandler = new(index, logger);
        await Archive(overlay, 1);

        await capturingHandler.Handle(new OverlayRevisionPublishedV3(
            overlay, 1, "Line", [], DateTimeOffset.UtcNow, Guid.CreateVersion7(), TestMetadata, Publication: 1));

        logger.Structured.ShouldHaveSingleItem().EventId.Name.ShouldBe("ReverseIndexIgnoredPublish");
    }

    [Fact]
    public async Task An_ignored_archive_is_logged_as_kept_and_not_as_dropped()
    {
        var overlay = Guid.CreateVersion7();
        CapturingLogger<OverlayRevisionArchivedV1Handler> logger = new();
        OverlayRevisionArchivedV1Handler capturingHandler = new(index, logger);

        await Publish(overlay, 1, "OEE {{oee}}");
        await Publish(overlay, 2, "OEE now {{oee}}");
        OverlayRevisionArchivedV1 archive = new(
            overlay,
            1,
            DateTimeOffset.UtcNow,
            Guid.CreateVersion7(),
            TestMetadata,
            Publication: 1);
        await capturingHandler.Handle(archive);

        var information = logger.Entries
            .Select((entry, position) => (entry.Level, Event: logger.Structured[position]))
            .Where(entry => entry.Level == LogLevel.Information)
            .ToList();
        var kept = information.ShouldHaveSingleItem().Event;
        kept.EventId.Name.ShouldBe("ReverseIndexKeptOverlay");
        kept.State["Overlay"].ShouldBe(overlay);
        kept.State["Revision"].ShouldBe(1);
        logger.Structured.ShouldNotContain(entry => entry.EventId.Name == "ReverseIndexDroppedOverlay");
    }
}
