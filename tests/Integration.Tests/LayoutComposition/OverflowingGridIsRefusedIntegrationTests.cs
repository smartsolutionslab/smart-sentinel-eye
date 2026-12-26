using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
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

    [Fact]
    public async Task The_database_refuses_a_live_revision_whose_grid_overflows_the_cell_cap()
    {
        using var layouts = await DresdenClientAsync();
        var camera = await LayoutRequests.RegisterCameraAsync(aspire, "dresden");
        var layoutIdentifier = await CreateDraftAsync(layouts, camera);
        await using var context = await aspire.CreateLayoutCompositionDbContextAsync();

        var refused = await Should.ThrowAsync<PostgresException>(() => context.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE layout_revisions SET grid_rows = 65536, grid_cols = 65536 WHERE layout_id = {layoutIdentifier}"));

        refused.SqlState.ShouldBe(PostgresErrorCodes.CheckViolation);
        refused.ConstraintName.ShouldBe("ck_layout_revisions_grid_within_cap");
    }

    [Fact]
    public async Task The_database_refuses_a_tile_whose_span_is_below_one()
    {
        using var layouts = await DresdenClientAsync();
        var camera = await LayoutRequests.RegisterCameraAsync(aspire, "dresden");
        var layoutIdentifier = await CreateDraftAsync(layouts, camera);
        await using var context = await aspire.CreateLayoutCompositionDbContextAsync();

        var refused = await Should.ThrowAsync<PostgresException>(() => context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE layout_revision_tiles SET row_span = 0
            WHERE revision_id IN (SELECT revision_id FROM layout_revisions WHERE layout_id = {layoutIdentifier})
            """));

        refused.ConstraintName.ShouldBe("ck_layout_revision_tiles_span_at_least_one");
    }

    [Fact]
    public async Task Branching_off_an_archived_revision_with_a_stored_overflowing_grid_is_refused_as_unprocessable()
    {
        using var layouts = await DresdenClientAsync();
        var camera = await LayoutRequests.RegisterCameraAsync(aspire, "dresden");
        var layoutIdentifier = await CreateDraftAsync(layouts, camera);
        (await LayoutRequests.PostAsync(layouts, layoutIdentifier, "revisions/1/archive")).EnsureSuccessStatusCode();
        await using var context = await aspire.CreateLayoutCompositionDbContextAsync();
        await context.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE layout_revisions SET grid_rows = 65536, grid_cols = 65536 WHERE layout_id = {layoutIdentifier}");

        var refused = await LayoutRequests.PostAsync(layouts, layoutIdentifier, "draft");

        refused.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity, await BodyAsync(refused));
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("title").GetString().ShouldBe("LAYOUT_REVISION_GRID_INVALID");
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
