using System.Text.Json;
using SmartSentinelEye.Integration.Tests.Builders.LayoutComposition;
using SmartSentinelEye.Integration.Tests.Builders.SystemVariables;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.SystemVariables;

/// <summary>
/// Spec 274, plan.md §3.3 (issue #2358) — after the literal reads move off
/// the <c>{name}</c> collision path, <c>GetOverlaySnapshot</c> and
/// <c>ResolveOverlayText</c> must keep answering exactly as before, just at
/// <c>/system-variables/-/snapshot</c> and <c>/system-variables/-/resolve</c>.
///
/// <para>
/// Each fact exercises the real handler end-to-end (a resolved overlay
/// snapshot, a resolved preview), not merely that the route exists, so a
/// regression that maps the new path but breaks what it returns is still
/// caught.
/// </para>
/// </summary>
[Collection(AspireCollection.Name)]
public sealed class MovedSnapshotAndResolveRoutesIntegrationTests(AspireFixture aspire) : IAsyncLifetime
{
    public async ValueTask InitializeAsync()
    {
        await aspire.ResetSystemVariablesAsync();
        await aspire.ResetLayoutCompositionAsync();
        await aspire.ResetOverlayDesignerAsync();
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task The_overlay_snapshot_still_resolves_at_its_new_route()
    {
        using var variables = await aspire.CreateAdminClientAsync("system-variables");
        using var overlays = await aspire.CreateAdminClientAsync("overlay-designer");

        var variableName = VariableRequests.UniqueName();
        (await variables.PostAsJsonAsync("/system-variables", new DefineVariableBodyBuilder()
            .WithName(variableName)
            .WithType("Number")
            .WithInitialValue("42")
            .WithTruthyLabel((string?)null)
            .WithFalsyLabel((string?)null)
            .Build())).EnsureSuccessStatusCode();

        var overlay = await OverlayRequests.PublishWithLabelAsync(
            overlays, $"Value: {{{{{variableName}}}}}", "Rst");

        await PublishAMunichLayoutReferencingAsync(overlay);
        // Polls the NEW /-/snapshot path purely as a readiness signal that the
        // reverse index has picked the overlay up; the assertion below reads
        // the same path.
        await OverlaySnapshotReadiness.WaitUntilResolvableAsync(variables, overlay, variableName);

        var response = await variables.GetAsync(
            $"/system-variables/-/snapshot?overlayIdentifier={overlay}&fabId=munich");
        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.ShouldBe(
            HttpStatusCode.OK,
            $"GET /system-variables/-/snapshot did not answer 200. Response: {body}");

        OverlaySnapshotReadiness.ResolvedTextIn(body).ShouldBe("Value: 42");
    }

    [Fact]
    public async Task The_resolve_preview_still_resolves_at_its_new_route()
    {
        using var variables = await aspire.CreateAdminClientAsync("system-variables");
        var name = VariableRequests.UniqueName();
        (await variables.PostAsJsonAsync("/system-variables", new DefineVariableBodyBuilder()
            .WithName(name)
            .WithType("Number")
            .WithInitialValue("7")
            .WithTruthyLabel((string?)null)
            .WithFalsyLabel((string?)null)
            .Build())).EnsureSuccessStatusCode();

        var response = await variables.GetAsync(
            $"/system-variables/-/resolve?text={Uri.EscapeDataString($"{{{{{name}}}}}")}&fabId=munich");
        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.ShouldBe(
            HttpStatusCode.OK,
            $"GET /system-variables/-/resolve did not answer 200. Response: {body}");

        JsonDocument.Parse(body).RootElement.GetProperty("resolvedText").GetString().ShouldBe("7");
    }

    private async Task PublishAMunichLayoutReferencingAsync(Guid overlay)
    {
        using var layouts = await aspire.CreateAdminClientAsync("layout-composition");

        var createLayoutBody = new CreateLayoutBodyBuilder()
            .WithName($"Wall-{Guid.NewGuid():N}"[..16])
            .WithGrid(1, 1)
            .WithTiles(new LayoutTileBodyBuilder()
                .WithCamera(await LayoutRequests.RegisterCameraAsync(aspire, "munich"))
                .WithOverlay(overlay)
                .At(0, 0)
                .Build())
            .Build();
        var created = await layouts.PostAsJsonAsync("/layouts", createLayoutBody);
        created.EnsureSuccessStatusCode();

        var layout = await created.Content.ReadFromJsonAsync<Guid>();
        (await LayoutRequests.PostAsync(layouts, layout, "revisions/1/publish")).EnsureSuccessStatusCode();
    }
}
