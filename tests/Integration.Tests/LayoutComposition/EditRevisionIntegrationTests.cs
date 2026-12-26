using System.Text.Json;
using SmartSentinelEye.Integration.Tests.Builders.LayoutComposition;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.LayoutComposition;

/// <summary>
/// Spec 003 T089 — drives the US4 revision-chain path end-to-end:
/// publish revision 1, branch + edit a new draft, publish the new
/// revision, observe that revision 1 was auto-archived in the same
/// transaction.
/// </summary>
[Collection(AspireCollection.Name)]
public sealed class EditRevisionIntegrationTests(AspireFixture aspire) : IAsyncLifetime
{
    public async ValueTask InitializeAsync()
    {
        await aspire.ResetLayoutCompositionAsync();
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Publishing_a_new_revision_atomically_archives_the_previous_Published_revision()
    {
        using var layouts = await aspire.CreateAdminClientAsync("layout-composition");
        var camera1 = await LayoutRequests.RegisterCameraAsync(aspire);
        var camera2 = await LayoutRequests.RegisterCameraAsync(aspire);

        var layoutIdentifier = await CreateAndPublishAsync(layouts, "Line-Edit", camera1);

        var branched = await LayoutRequests.PostAsync(layouts, layoutIdentifier, "draft");
        branched.StatusCode.ShouldBe(HttpStatusCode.Created);
        var draftNumber = await branched.Content.ReadFromJsonAsync<int>();
        draftNumber.ShouldBe(2);

        var edited = await LayoutRequests.PatchAsync(
            layouts, layoutIdentifier, $"revisions/{draftNumber}",
            new EditLayoutRevisionBodyBuilder()
                .WithTiles(new LayoutTileBodyBuilder().WithCamera(camera2).Build())
                .Build());
        edited.EnsureSuccessStatusCode();

        var published = await LayoutRequests.PostAsync(
            layouts, layoutIdentifier, $"revisions/{draftNumber}/publish");
        published.EnsureSuccessStatusCode();

        var fetched = await layouts.GetAsync($"/layouts/{layoutIdentifier}");
        fetched.EnsureSuccessStatusCode();
        var payload = await fetched.Content.ReadFromJsonAsync<JsonElement>();
        var revisions = payload.GetProperty("revisions");
        revisions.GetArrayLength().ShouldBe(2);

        var byNumber = revisions
            .EnumerateArray()
            .ToDictionary(e => e.GetProperty("revisionNumber").GetInt32(), e => e);
        byNumber[1].GetProperty("state").GetString().ShouldBe("Archived");
        byNumber[2].GetProperty("state").GetString().ShouldBe("Published");
        byNumber[2].GetProperty("tiles").EnumerateArray().Single()
            .GetProperty("cameraIdentifier").GetGuid().ShouldBe(camera2);
    }

    [Fact]
    public async Task Reverting_a_Published_revision_brings_it_back_to_Draft()
    {
        using var layouts = await aspire.CreateAdminClientAsync("layout-composition");
        var layoutIdentifier = await CreateAndPublishAsync(
            layouts, "Line-Revert", await LayoutRequests.RegisterCameraAsync(aspire));

        var reverted = await LayoutRequests.PostAsync(layouts, layoutIdentifier, "revisions/1/revert");
        reverted.EnsureSuccessStatusCode();

        var fetched = await layouts.GetAsync($"/layouts/{layoutIdentifier}");
        var payload = await fetched.Content.ReadFromJsonAsync<JsonElement>();
        payload.GetProperty("revisions")[0].GetProperty("state").GetString().ShouldBe("Draft");
    }

    [Fact]
    public async Task Publishing_the_older_of_two_drafts_archives_the_newer_Published_revision()
    {
        using var layouts = await aspire.CreateAdminClientAsync("layout-composition");
        var layoutIdentifier = await CreateAndPublishAsync(
            layouts, "Line-Older", await LayoutRequests.RegisterCameraAsync(aspire));

        (await LayoutRequests.PostAsync(layouts, layoutIdentifier, "draft")).EnsureSuccessStatusCode();
        (await LayoutRequests.PostAsync(layouts, layoutIdentifier, "revisions/1/revert")).EnsureSuccessStatusCode();
        (await LayoutRequests.PostAsync(layouts, layoutIdentifier, "revisions/2/publish")).EnsureSuccessStatusCode();

        var publishedOlder = await LayoutRequests.PostAsync(layouts, layoutIdentifier, "revisions/1/publish");

        publishedOlder.StatusCode.ShouldBe(HttpStatusCode.OK, await publishedOlder.Content.ReadAsStringAsync());
        var fetched = await layouts.GetAsync($"/layouts/{layoutIdentifier}");
        var payload = await fetched.Content.ReadFromJsonAsync<JsonElement>();
        var states = payload.GetProperty("revisions")
            .EnumerateArray()
            .ToDictionary(e => e.GetProperty("revisionNumber").GetInt32(), e => e.GetProperty("state").GetString());
        states[1].ShouldBe("Published");
        states[2].ShouldBe("Archived");
    }

    [Fact]
    public async Task Listing_by_state_answers_only_the_layouts_with_a_revision_in_that_state()
    {
        using var layouts = await aspire.CreateAdminClientAsync("layout-composition");
        var camera = await LayoutRequests.RegisterCameraAsync(aspire);
        var published = await CreateAndPublishAsync(layouts, "Line-Pub", camera);
        var withDraft = await CreateAndPublishAsync(layouts, "Line-Drf", camera);
        (await LayoutRequests.PostAsync(layouts, withDraft, "draft")).EnsureSuccessStatusCode();

        var drafts = await layouts.GetStringAsync("/layouts?state=Draft");
        var archived = await layouts.GetStringAsync("/layouts?state=Archived");

        drafts.ShouldContain(withDraft.ToString());
        drafts.ShouldNotContain(published.ToString());
        archived.ShouldNotContain(withDraft.ToString());
    }

    [Fact]
    public async Task Branching_a_chain_without_a_Published_revision_returns_409()
    {
        using var layouts = await aspire.CreateAdminClientAsync("layout-composition");
        var created = await layouts.PostAsJsonAsync(
            "/layouts", SingleTileBody($"Drf-{Guid.NewGuid():N}".Substring(0, 16), await LayoutRequests.RegisterCameraAsync(aspire)));
        created.EnsureSuccessStatusCode();
        var layoutIdentifier = await created.Content.ReadFromJsonAsync<Guid>();

        var branchAttempt = await LayoutRequests.PostAsync(layouts, layoutIdentifier, "draft");
        branchAttempt.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    private static Task<Guid> CreateAndPublishAsync(HttpClient layouts, string namePrefix, Guid camera)
        => LayoutRequests.PublishLayoutAsync(
            layouts,
            camera,
            $"{namePrefix}-{Guid.NewGuid():N}".Substring(0, 16),
            "munich",
            CancellationToken.None);

    private static CreateLayoutBody SingleTileBody(string name, Guid camera) => new CreateLayoutBodyBuilder()
        .WithName(name)
        .WithTiles(new LayoutTileBodyBuilder().WithCamera(camera).Build())
        .Build();
}
