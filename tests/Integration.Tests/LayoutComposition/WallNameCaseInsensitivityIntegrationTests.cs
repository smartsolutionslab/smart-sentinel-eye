using System.Text.Json;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.LayoutComposition;

/// <summary>
/// Phase-6 remediation on spec 258 US1: <c>ux_walls_fab_name_ci</c> is a
/// case-insensitive unique index on <c>(fab, lower(name))</c>, but
/// <c>WallRepository.FindByNameAsync</c> used to compare names with ordinal
/// equality. A name differing only in case from an existing wall passed the
/// application-level check and then failed the database constraint,
/// surfacing as a generic <c>409 RESOURCE_ALREADY_EXISTS</c> instead of the
/// typed <c>WALL_NAME_TAKEN</c> every other duplicate-name case gets.
/// </summary>
[Collection(AspireCollection.Name)]
public sealed class WallNameCaseInsensitivityIntegrationTests(AspireFixture aspire) : IAsyncLifetime
{
    public async ValueTask InitializeAsync() => await aspire.ResetLayoutCompositionAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task A_wall_name_differing_only_in_case_from_an_existing_one_is_refused_with_WALL_NAME_TAKEN()
    {
        using var layouts = await aspire.CreateAdminClientAsync("layout-composition");
        var a = await PublishedLayoutAsync(layouts);
        var b = await PublishedLayoutAsync(layouts);
        var original = $"Line-{Guid.NewGuid():N}"[..16];
        var differingOnlyInCase = original.ToUpperInvariant();

        (await CreateWallAsync(layouts, original, [a, b])).StatusCode.ShouldBe(HttpStatusCode.Created);

        var refused = await CreateWallAsync(layouts, differingOnlyInCase, [a, b]);

        refused.StatusCode.ShouldBe(HttpStatusCode.Conflict, await BodyAsync(refused));
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("title").GetString().ShouldBe("WALL_NAME_TAKEN");
    }

    private Task<Guid> PublishedLayoutAsync(HttpClient layouts) =>
        LayoutRequests.PublishedLayoutAsync(aspire, layouts, "W", "munich", CancellationToken.None);

    private static Task<HttpResponseMessage> CreateWallAsync(HttpClient layouts, string name, IReadOnlyList<Guid> scenes) =>
        LayoutRequests.CreateWallAsync(layouts, name, scenes, null, CancellationToken.None);

    private static async Task<string> BodyAsync(HttpResponseMessage response) =>
        $"body: {await response.Content.ReadAsStringAsync()}";
}
