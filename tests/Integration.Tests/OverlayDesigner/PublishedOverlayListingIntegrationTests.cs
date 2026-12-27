using System.Text.Json;
using SmartSentinelEye.Integration.Tests.Builders.OverlayDesigner;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.OverlayDesigner;

[Collection(AspireCollection.Name)]
public sealed class PublishedOverlayListingIntegrationTests(AspireFixture aspire)
{
    [Fact]
    public async Task The_published_listing_carries_the_published_revision_of_a_chain_that_also_has_archived_and_draft_ones()
    {
        using var overlays = await aspire.CreateAdminClientAsync("overlay-designer");
        var overlay = await OverlayRequests.PublishWithLabelAsync(overlays, "first", "Lst");
        (await OverlayRequests.PostAsync(overlays, overlay, "draft")).EnsureSuccessStatusCode();
        var edited = new EditOverlayDraftBodyBuilder()
            .WithElements(
                new OverlayElementBodyBuilder().WithText("second, above").Build(),
                new OverlayElementBodyBuilder().WithText("second, below").Build())
            .Build();
        (await OverlayRequests.PatchAsync(overlays, overlay, "revisions/2", edited)).EnsureSuccessStatusCode();
        (await OverlayRequests.PostAsync(overlays, overlay, "revisions/2/publish")).EnsureSuccessStatusCode();
        (await OverlayRequests.PostAsync(overlays, overlay, "draft")).EnsureSuccessStatusCode();
        var chain = await overlays.GetFromJsonAsync<JsonElement>($"/overlays/{overlay}");
        var published = chain.GetProperty("revisions").EnumerateArray()
            .Single(revision => revision.GetProperty("state").GetString() == "Published");

        var listing = await overlays.GetFromJsonAsync<JsonElement>("/overlays?state=Published");

        var listed = listing.GetProperty("published").EnumerateArray()
            .Single(row => row.GetProperty("overlayIdentifier").GetGuid() == overlay);
        listed.GetProperty("name").GetString().ShouldBe(chain.GetProperty("name").GetString());
        listed.GetProperty("revisionNumber").GetInt32().ShouldBe(2);
        listed.GetProperty("elements").GetArrayLength().ShouldBe(2);
        listed.GetProperty("elements").GetRawText().ShouldBe(published.GetProperty("elements").GetRawText());
        listed.GetProperty("publishedAt").GetRawText().ShouldBe(published.GetProperty("publishedAt").GetRawText());
    }
}
