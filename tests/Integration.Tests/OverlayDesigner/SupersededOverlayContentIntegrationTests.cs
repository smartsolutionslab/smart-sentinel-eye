using System.Text.Json;
using System.Text.Json.Nodes;
using SmartSentinelEye.Integration.Tests.Builders.OverlayDesigner;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.OverlayDesigner;

[Collection(AspireCollection.Name)]
public sealed class SupersededOverlayContentIntegrationTests(AspireFixture aspire)
{
    [Fact]
    public async Task The_full_list_carries_what_the_single_read_does_except_the_elements_of_superseded_revisions()
    {
        using var overlays = await aspire.CreateAdminClientAsync("overlay-designer");
        var overlay = await OverlayRequests.PublishWithLabelAsync(overlays, "first", "Sup");
        (await OverlayRequests.PostAsync(overlays, overlay, "draft")).EnsureSuccessStatusCode();
        var edited = new EditOverlayDraftBodyBuilder()
            .WithElements(
                new OverlayElementBodyBuilder().WithText("second, below").Build(),
                new OverlayElementBodyBuilder().WithText("second, above").Build())
            .Build();
        (await OverlayRequests.PatchAsync(overlays, overlay, "revisions/2", edited)).EnsureSuccessStatusCode();
        (await OverlayRequests.PostAsync(overlays, overlay, "revisions/2/publish")).EnsureSuccessStatusCode();
        (await OverlayRequests.PostAsync(overlays, overlay, "draft")).EnsureSuccessStatusCode();

        (await StatesOfComparedRevisionsAsync(overlays, overlay, superseded: [1])).ShouldBe(["Archived", "Published", "Draft"]);

        (await OverlayRequests.PostAsync(overlays, overlay, "revisions/2/archive")).EnsureSuccessStatusCode();
        (await OverlayRequests.PostAsync(overlays, overlay, "revisions/3/archive")).EnsureSuccessStatusCode();

        (await StatesOfComparedRevisionsAsync(overlays, overlay, superseded: [1, 2])).ShouldBe(["Archived", "Archived", "Archived"]);
    }

    /// <summary>Compares every revision in the list with the single read, and returns their states.</summary>
    private static async Task<string[]> StatesOfComparedRevisionsAsync(HttpClient overlays, Guid overlay, int[] superseded)
    {
        var single = await overlays.GetFromJsonAsync<JsonElement>($"/overlays/{overlay}");
        var listing = await overlays.GetFromJsonAsync<JsonElement>("/overlays");
        var listed = listing.GetProperty("chains").EnumerateArray()
            .Single(row => row.GetProperty("overlayIdentifier").GetGuid() == overlay);
        var expected = JsonNode.Parse(single.GetRawText())!;
        foreach (var revision in expected["revisions"]!.AsArray())
        {
            revision!["elements"]!.AsArray().ShouldNotBeEmpty();
            if (superseded.Contains(revision["revisionNumber"]!.GetValue<int>()))
            {
                revision["elements"] = null;
            }
        }

        JsonNode.Parse(listed.GetRawText())!.ToJsonString().ShouldBe(expected.ToJsonString());

        return [.. expected["revisions"]!.AsArray().Select(revision => revision!["state"]!.GetValue<string>())];
    }
}
