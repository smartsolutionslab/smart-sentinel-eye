using System.Text.Json;
using SmartSentinelEye.Integration.Tests.Builders.LayoutComposition;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.LayoutComposition;

[Collection(AspireCollection.Name)]
public sealed class OverflowingGridIsRefusedIntegrationTests(AspireFixture aspire) : IAsyncLifetime
{
    private const string DresdenOperator = "op-dresden@dresden.test";
    private const string OperatorPassword = SeededCredentials.OpDresden;

    public async ValueTask InitializeAsync() => await aspire.ResetLayoutCompositionAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task A_layout_create_whose_grid_overflows_the_cell_count_is_refused_as_invalid_input()
    {
        using var layouts = await DresdenClientAsync();
        var camera = await LayoutRequests.RegisterCameraAsync(aspire, "dresden");
        var name = UniqueName();

        var refused = await layouts.PostAsJsonAsync(
            "/layouts",
            new CreateLayoutBodyBuilder()
                .WithName(name)
                .WithGrid(65536, 65536)
                .WithTiles(new LayoutTileBodyBuilder().WithCamera(camera).Build())
                .Build());

        refused.StatusCode.ShouldBe(HttpStatusCode.BadRequest, await BodyAsync(refused));
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("title").GetString().ShouldBe("LAYOUT_INVALID_INPUT");
        problem.GetProperty("detail").GetString().ShouldBe("rows must be in [1, 9]; got 65536. (Parameter 'rows')");

        (await NamesAsync(layouts)).ShouldNotContain(name);
    }

    [Fact]
    public async Task Editing_a_draft_revision_to_a_grid_that_overflows_the_cell_count_is_refused_and_leaves_the_draft_unchanged()
    {
        using var layouts = await DresdenClientAsync();
        var camera = await LayoutRequests.RegisterCameraAsync(aspire, "dresden");
        var layoutIdentifier = await CreateDraftAsync(layouts, camera);

        var refused = await LayoutRequests.PatchAsync(
            layouts,
            layoutIdentifier,
            "revisions/1",
            new EditLayoutRevisionBodyBuilder()
                .WithGrid(2, int.MaxValue)
                .WithTiles(new LayoutTileBodyBuilder().WithCamera(camera).Build())
                .Build());

        refused.StatusCode.ShouldBe(HttpStatusCode.BadRequest, await BodyAsync(refused));
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("title").GetString().ShouldBe("LAYOUT_INVALID_INPUT");
        problem.GetProperty("detail").GetString().ShouldBe("cols must be in [1, 9]; got 2147483647. (Parameter 'cols')");

        var fetched = await layouts.GetAsync($"/layouts/{layoutIdentifier}");
        fetched.EnsureSuccessStatusCode();
        var layout = await fetched.Content.ReadFromJsonAsync<JsonElement>();
        var revision1 = layout.GetProperty("revisions").EnumerateArray()
            .Single(revision => revision.GetProperty("revisionNumber").GetInt32() == 1);
        revision1.GetProperty("gridRows").GetInt32().ShouldBe(1);
        revision1.GetProperty("gridCols").GetInt32().ShouldBe(1);
        revision1.GetProperty("tiles").GetArrayLength().ShouldBe(1);
        revision1.GetProperty("tiles")[0].GetProperty("cameraIdentifier").GetGuid().ShouldBe(camera);
    }

    private Task<HttpClient> DresdenClientAsync() =>
        aspire.CreateAuthenticatedClientAsync("layout-composition", DresdenOperator, OperatorPassword);

    private static async Task<Guid> CreateDraftAsync(HttpClient layouts, Guid camera)
    {
        var created = await layouts.PostAsJsonAsync(
            "/layouts",
            new CreateLayoutBodyBuilder()
                .WithName(UniqueName())
                .WithTiles(new LayoutTileBodyBuilder().WithCamera(camera).Build())
                .Build());
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        return await created.Content.ReadFromJsonAsync<Guid>();
    }

    private static async Task<string[]> NamesAsync(HttpClient layouts)
    {
        var listed = await layouts.GetAsync("/layouts");
        listed.EnsureSuccessStatusCode();
        var page = await listed.Content.ReadFromJsonAsync<JsonElement>();

        return [.. page.GetProperty("chains").EnumerateArray()
            .Select(row => row.GetProperty("name").GetString()!)];
    }

    private static string UniqueName() => $"L-{Guid.NewGuid():N}"[..12];

    private async Task<string> BodyAsync(HttpResponseMessage response) =>
        $"body: {await response.Content.ReadAsStringAsync()}{Environment.NewLine}" +
        $"layout-composition log:{Environment.NewLine}{aspire.RecentLogs("layout-composition")}";
}
