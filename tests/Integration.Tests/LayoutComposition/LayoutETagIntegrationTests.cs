using System.Text.Json;
using SmartSentinelEye.Integration.Tests.Builders.LayoutComposition;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.LayoutComposition;

/// <summary>
/// Spec 012 T015 — the read side has to hand the caller a version, or there
/// is nothing to put in <c>If-Match</c> and the cross-request check
/// degrades to no check at all (ADR-0113 Layer 1).
/// </summary>
[Collection(AspireCollection.Name)]
public sealed class LayoutETagIntegrationTests(AspireFixture aspire) : IAsyncLifetime
{
    public async ValueTask InitializeAsync()
    {
        await aspire.ResetLayoutCompositionAsync();
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Reading_a_layout_returns_an_ETag_matching_the_version_in_the_body()
    {
        using var layouts = await aspire.CreateAdminClientAsync("layout-composition");
        var layoutIdentifier = await CreateDraftAsync(layouts);

        var fetched = await layouts.GetAsync($"/layouts/{layoutIdentifier}");
        fetched.EnsureSuccessStatusCode();

        var payload = await fetched.Content.ReadFromJsonAsync<JsonElement>();
        var version = payload.GetProperty("version").GetInt32();

        fetched.Headers.ETag.ShouldNotBeNull();
        fetched.Headers.ETag.Tag.ShouldBe($"\"{version}\"");
        fetched.Headers.ETag.IsWeak.ShouldBeFalse();
    }

    [Fact]
    public async Task The_list_endpoint_carries_a_version_on_every_chain()
    {
        using var layouts = await aspire.CreateAdminClientAsync("layout-composition");
        await CreateDraftAsync(layouts);

        var listed = await layouts.GetAsync("/layouts");
        listed.EnsureSuccessStatusCode();

        var payload = await listed.Content.ReadFromJsonAsync<JsonElement>();
        var chains = payload.GetProperty("chains");

        chains.GetArrayLength().ShouldBeGreaterThan(0);
        foreach (var chain in chains.EnumerateArray())
        {
            chain.TryGetProperty("version", out var version).ShouldBeTrue();
            version.GetInt32().ShouldBeGreaterThanOrEqualTo(0);
        }
    }

    [Fact]
    public async Task A_mutation_without_If_Match_is_refused_with_428()
    {
        using var layouts = await aspire.CreateAdminClientAsync("layout-composition");
        var layoutIdentifier = await CreateDraftAsync(layouts);

        var published = await layouts.PostAsync(
            $"/layouts/{layoutIdentifier}/revisions/1/publish", content: null);

        published.StatusCode.ShouldBe(HttpStatusCode.PreconditionRequired);
    }

    // The scenario ADR-0043 describes and an EF token can never see: a caller
    // acting on a version it read before someone else moved the chain.
    [Fact]
    public async Task A_mutation_carrying_a_superseded_version_is_refused_with_409()
    {
        using var layouts = await aspire.CreateAdminClientAsync("layout-composition");
        var layoutIdentifier = await CreateDraftAsync(layouts);
        var readAt = await LayoutRequests.VersionAsync(layouts, layoutIdentifier);

        var published = await LayoutRequests.PostAsync(
            layouts, layoutIdentifier, "revisions/1/publish");
        published.EnsureSuccessStatusCode();

        HttpRequestMessage stale = new(HttpMethod.Post, $"/layouts/{layoutIdentifier}/revisions/1/archive");
        stale.Headers.TryAddWithoutValidation("If-Match", $"\"{readAt}\"");
        var refused = await layouts.SendAsync(stale);

        refused.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("title").GetString().ShouldBe("LAYOUT_REVISION_STALE");
    }

    [Fact]
    public async Task The_same_mutation_succeeds_once_the_caller_re_reads()
    {
        using var layouts = await aspire.CreateAdminClientAsync("layout-composition");
        var layoutIdentifier = await CreateDraftAsync(layouts);

        var published = await LayoutRequests.PostAsync(
            layouts, layoutIdentifier, "revisions/1/publish");
        published.EnsureSuccessStatusCode();

        var archived = await LayoutRequests.PostAsync(
            layouts, layoutIdentifier, "revisions/1/archive");

        archived.EnsureSuccessStatusCode();
    }

    private async Task<Guid> CreateDraftAsync(HttpClient layouts)
    {
        var name = $"Etag-{Guid.NewGuid():N}"[..16];

        // A real camera, in the layout's fab: since spec 017 FR-014 a tile
        // cannot name one that does not exist.
        var camera = await LayoutRequests.RegisterCameraAsync(aspire);

        var created = await layouts.PostAsJsonAsync("/layouts", new CreateLayoutBodyBuilder()
            .WithName(name)
            .WithTiles(new LayoutTileBodyBuilder().WithCamera(camera).Build())
            .Build());
        created.EnsureSuccessStatusCode();

        return await created.Content.ReadFromJsonAsync<Guid>();
    }
}
