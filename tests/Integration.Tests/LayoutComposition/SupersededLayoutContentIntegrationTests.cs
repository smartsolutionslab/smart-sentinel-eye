using System.Text.Json;
using System.Text.Json.Nodes;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.LayoutComposition;

[Collection(AspireCollection.Name)]
public sealed class SupersededLayoutContentIntegrationTests(AspireFixture aspire)
{
    [Fact]
    public async Task The_full_list_carries_what_the_single_read_does_except_the_tiles_of_superseded_revisions()
    {
        using var layouts = await aspire.CreateAdminClientAsync("layout-composition");
        var layout = await LayoutRequests.PublishedLayoutAsync(aspire, layouts, "Sup", "munich", CancellationToken.None);
        (await LayoutRequests.PostAsync(layouts, layout, "draft")).EnsureSuccessStatusCode();
        (await LayoutRequests.PostAsync(layouts, layout, "revisions/2/publish")).EnsureSuccessStatusCode();
        (await LayoutRequests.PostAsync(layouts, layout, "draft")).EnsureSuccessStatusCode();

        (await StatesOfComparedRevisionsAsync(layouts, layout, superseded: [1])).ShouldBe(["Archived", "Published", "Draft"]);

        (await LayoutRequests.PostAsync(layouts, layout, "revisions/2/archive")).EnsureSuccessStatusCode();
        (await LayoutRequests.PostAsync(layouts, layout, "revisions/3/archive")).EnsureSuccessStatusCode();

        (await StatesOfComparedRevisionsAsync(layouts, layout, superseded: [1, 2])).ShouldBe(["Archived", "Archived", "Archived"]);
    }

    /// <summary>Compares every revision in the list with the single read, and returns their states.</summary>
    private static async Task<string[]> StatesOfComparedRevisionsAsync(HttpClient layouts, Guid layout, int[] superseded)
    {
        var single = await layouts.GetFromJsonAsync<JsonElement>($"/layouts/{layout}");
        var listing = await layouts.GetFromJsonAsync<JsonElement>("/layouts");
        var listed = listing.GetProperty("chains").EnumerateArray()
            .Single(row => row.GetProperty("layoutIdentifier").GetGuid() == layout);
        var expected = JsonNode.Parse(single.GetRawText())!;
        foreach (var revision in expected["revisions"]!.AsArray())
        {
            revision!["tiles"]!.AsArray().ShouldNotBeEmpty();
            if (superseded.Contains(revision["revisionNumber"]!.GetValue<int>()))
            {
                revision["tiles"] = null;
            }
        }

        JsonNode.Parse(listed.GetRawText())!.ToJsonString().ShouldBe(expected.ToJsonString());

        return [.. expected["revisions"]!.AsArray().Select(revision => revision!["state"]!.GetValue<string>())];
    }
}
