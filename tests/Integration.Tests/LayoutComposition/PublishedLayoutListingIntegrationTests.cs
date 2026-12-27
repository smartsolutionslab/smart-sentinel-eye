using System.Text.Json;
using SmartSentinelEye.Integration.Tests.Builders.LayoutComposition;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.LayoutComposition;

[Collection(AspireCollection.Name)]
public sealed class PublishedLayoutListingIntegrationTests(AspireFixture aspire)
{
    [Fact]
    public async Task The_published_listing_carries_the_published_revision_of_a_chain_that_also_has_archived_and_draft_ones()
    {
        using var layouts = await aspire.CreateAdminClientAsync("layout-composition");
        var layout = await LayoutRequests.PublishedLayoutAsync(aspire, layouts, "Lst", "munich", CancellationToken.None);
        (await LayoutRequests.PostAsync(layouts, layout, "draft")).EnsureSuccessStatusCode();
        var edited = new EditLayoutRevisionBodyBuilder()
            .WithGrid(1, 2)
            .WithTiles(
                new LayoutTileBodyBuilder().WithCamera(await LayoutRequests.RegisterCameraAsync(aspire, "munich")).At(0, 0).Build(),
                new LayoutTileBodyBuilder().WithCamera(await LayoutRequests.RegisterCameraAsync(aspire, "munich")).At(0, 1).Build())
            .Build();
        (await LayoutRequests.PatchAsync(layouts, layout, "revisions/2", edited)).EnsureSuccessStatusCode();
        (await LayoutRequests.PostAsync(layouts, layout, "revisions/2/publish")).EnsureSuccessStatusCode();
        (await LayoutRequests.PostAsync(layouts, layout, "draft")).EnsureSuccessStatusCode();
        var chain = await layouts.GetFromJsonAsync<JsonElement>($"/layouts/{layout}");
        var published = chain.GetProperty("revisions").EnumerateArray()
            .Single(revision => revision.GetProperty("state").GetString() == "Published");

        var listing = await layouts.GetFromJsonAsync<JsonElement>("/layouts?state=Published");

        var listed = listing.GetProperty("published").EnumerateArray()
            .Single(row => row.GetProperty("layoutIdentifier").GetGuid() == layout);
        listed.GetProperty("name").GetString().ShouldBe(chain.GetProperty("name").GetString());
        listed.GetProperty("revisionNumber").GetInt32().ShouldBe(2);
        listed.GetProperty("gridRows").GetInt32().ShouldBe(1);
        listed.GetProperty("gridCols").GetInt32().ShouldBe(2);
        listed.GetProperty("tiles").GetArrayLength().ShouldBe(2);
        listed.GetProperty("tiles").GetRawText().ShouldBe(published.GetProperty("tiles").GetRawText());
        listed.GetProperty("publishedAt").GetRawText().ShouldBe(published.GetProperty("publishedAt").GetRawText());
    }
}
