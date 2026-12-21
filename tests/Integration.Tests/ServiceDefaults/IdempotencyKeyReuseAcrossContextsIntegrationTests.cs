using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SmartSentinelEye.Integration.Tests.Builders.Automation;
using SmartSentinelEye.Integration.Tests.Builders.LayoutComposition;
using SmartSentinelEye.Integration.Tests.Builders.OverlayDesigner;
using SmartSentinelEye.Integration.Tests.Builders.SystemVariables;
using SmartSentinelEye.Integration.Tests.Fixtures;
using SmartSentinelEye.LayoutComposition.Domain.Layout;
using SmartSentinelEye.LayoutComposition.Domain.Wall;
using SmartSentinelEye.OverlayDesigner.Domain.Overlay;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.Integration.Tests.ServiceDefaults;

/// <summary>
/// Spec 302 (#2424/#2492) — one fact per remaining call site/context not
/// already covered by <c>Identity</c>, <c>CameraCatalog</c> or
/// <c>EventIngestion</c>'s own idempotency-reuse suites: Automation
/// (<c>POST /rules</c>), LayoutComposition (<c>POST /layouts</c>,
/// <c>POST /walls</c>), OverlayDesigner (<c>POST /overlays</c> — the one
/// fab-less call site, proving <see cref="Option{T}.None"/> still works) and
/// SystemVariables (<c>POST /system-variables</c>). Together with the other
/// three suites this hits all twelve call sites and all seven contexts'
/// migrations.
/// </summary>
[Collection(AspireCollection.Name)]
public class IdempotencyKeyReuseAcrossContextsIntegrationTests(AspireFixture aspire)
{
    private const string Fab = "munich";

    [Fact]
    public async Task A_key_reused_for_a_different_rule_is_refused()
    {
        using var rules = await aspire.CreateAdminClientAsync("automation");
        var first = UniqueName();
        var second = UniqueName();
        var key = $"key-{Guid.CreateVersion7():N}";

        var created = await rules.SendAsync(RuleRequest(first, key));
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await DiagnoseAsync("automation", created));

        var refused = await rules.SendAsync(RuleRequest(second, key));

        refused.StatusCode.ShouldBe(
            HttpStatusCode.UnprocessableEntity,
            "a key already used for the first rule must not be honoured for a different one: "
            + await DiagnoseAsync("automation", refused));
        (await TitleOfAsync(refused)).ShouldBe("IDEMPOTENCY_KEY_REUSED");

        var read = await rules.GetAsync($"/rules/{second}");
        read.StatusCode.ShouldBe(HttpStatusCode.NotFound, "the second rule must never have been created");
    }

    [Fact]
    public async Task A_key_reused_for_a_different_layout_is_refused()
    {
        using var layouts = await aspire.CreateAdminClientAsync("layout-composition");
        var camera = await LayoutRequests.RegisterCameraAsync(aspire, Fab);
        var first = UniqueName();
        var second = UniqueName();
        var key = $"key-{Guid.CreateVersion7():N}";

        var created = await layouts.SendAsync(LayoutRequest(first, camera, key));
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await DiagnoseAsync("layout-composition", created));

        var refused = await layouts.SendAsync(LayoutRequest(second, camera, key));

        refused.StatusCode.ShouldBe(
            HttpStatusCode.UnprocessableEntity,
            "a key already used for the first layout must not be honoured for a different one: "
            + await DiagnoseAsync("layout-composition", refused));
        (await TitleOfAsync(refused)).ShouldBe("IDEMPOTENCY_KEY_REUSED");

        (await CountLayoutsNamedAsync(second)).ShouldBe(
            0, "the second layout must never have been created by the refused request");
    }

    [Fact]
    public async Task A_key_reused_for_a_different_wall_is_refused()
    {
        using var layouts = await aspire.CreateAdminClientAsync("layout-composition");
        var sceneA = await PublishedLayoutAsync(layouts);
        var sceneB = await PublishedLayoutAsync(layouts);
        var first = UniqueName();
        var second = UniqueName();
        var key = $"key-{Guid.CreateVersion7():N}";

        var created = await layouts.SendAsync(WallRequest(first, [sceneA, sceneB], key));
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await DiagnoseAsync("layout-composition", created));

        var refused = await layouts.SendAsync(WallRequest(second, [sceneA, sceneB], key));

        refused.StatusCode.ShouldBe(
            HttpStatusCode.UnprocessableEntity,
            "a key already used for the first wall must not be honoured for a different one: "
            + await DiagnoseAsync("layout-composition", refused));
        (await TitleOfAsync(refused)).ShouldBe("IDEMPOTENCY_KEY_REUSED");

        (await CountWallsNamedAsync(second)).ShouldBe(
            0, "the second wall must never have been created by the refused request");
    }

    /// <summary>The one fab-less call site: proves <see cref="Option{T}.None"/> is still handled correctly.</summary>
    [Fact]
    public async Task A_key_reused_for_a_different_overlay_is_refused()
    {
        using var overlays = await aspire.CreateAdminClientAsync("overlay-designer");
        var first = UniqueName();
        var second = UniqueName();
        var key = $"key-{Guid.CreateVersion7():N}";

        var created = await overlays.SendAsync(OverlayRequest(first, key));
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await DiagnoseAsync("overlay-designer", created));

        var refused = await overlays.SendAsync(OverlayRequest(second, key));

        refused.StatusCode.ShouldBe(
            HttpStatusCode.UnprocessableEntity,
            "a key already used for the first overlay must not be honoured for a different one: "
            + await DiagnoseAsync("overlay-designer", refused));
        (await TitleOfAsync(refused)).ShouldBe("IDEMPOTENCY_KEY_REUSED");

        (await CountOverlaysNamedAsync(second)).ShouldBe(
            0, "the second overlay must never have been created by the refused request");
    }

    [Fact]
    public async Task A_key_reused_for_a_different_system_variable_is_refused()
    {
        using var variables = await aspire.CreateAdminClientAsync("system-variables");
        var first = UniqueVariableName();
        var second = UniqueVariableName();
        var key = $"key-{Guid.CreateVersion7():N}";

        var created = await variables.SendAsync(VariableRequest(first, key));
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await DiagnoseAsync("system-variables", created));

        var refused = await variables.SendAsync(VariableRequest(second, key));

        refused.StatusCode.ShouldBe(
            HttpStatusCode.UnprocessableEntity,
            "a key already used for the first variable must not be honoured for a different one: "
            + await DiagnoseAsync("system-variables", refused));
        (await TitleOfAsync(refused)).ShouldBe("IDEMPOTENCY_KEY_REUSED");

        var read = await variables.GetAsync($"/system-variables/{second}");
        read.StatusCode.ShouldBe(HttpStatusCode.NotFound, "the second variable must never have been created");
    }

    // ---- request builders ---------------------------------------------------

    private static HttpRequestMessage RuleRequest(string name, string key)
    {
        HttpRequestMessage request = new(HttpMethod.Post, "/rules")
        {
            Content = JsonContent.Create(new CreateRuleBodyBuilder()
                .WithName(name)
                .WithTriggerSource("plc")
                .WithTriggerKind("PlcCycleStart")
                .WithPredicate("$.payload.cycleTime <= 30")
                .WithActionType("SetVariableValue")
                .WithVariableName("oeeLine1")
                .WithValueExpression("100 - $.payload.cycleTime * 2")
                .WithOverlayIdentifier((Guid?)null)
                .WithDurationMs((int?)null)
                .Build()),
        };
        request.Headers.TryAddWithoutValidation("Idempotency-Key", key);

        return request;
    }

    private static HttpRequestMessage LayoutRequest(string name, Guid camera, string key)
    {
        HttpRequestMessage request = new(HttpMethod.Post, "/layouts")
        {
            Content = JsonContent.Create(new CreateLayoutBodyBuilder()
                .WithName(name)
                .WithGrid(1, 1)
                .WithTiles(new LayoutTileBodyBuilder().WithCamera(camera).At(0, 0).Build())
                .Build()),
        };
        request.Headers.TryAddWithoutValidation("Idempotency-Key", key);

        return request;
    }

    private static HttpRequestMessage WallRequest(string name, IReadOnlyList<Guid> scenes, string key)
    {
        HttpRequestMessage request = new(HttpMethod.Post, "/walls")
        {
            Content = JsonContent.Create(new CreateWallBodyBuilder().WithName(name).WithScenes([.. scenes]).Build()),
        };
        request.Headers.TryAddWithoutValidation("Idempotency-Key", key);

        return request;
    }

    private static HttpRequestMessage OverlayRequest(string name, string key)
    {
        HttpRequestMessage request = new(HttpMethod.Post, "/overlays")
        {
            Content = JsonContent.Create(new CreateOverlayBodyBuilder().WithName(name).WithElements(SampleLabelBody()).Build()),
        };
        request.Headers.TryAddWithoutValidation("Idempotency-Key", key);

        return request;
    }

    private static HttpRequestMessage VariableRequest(string name, string key)
    {
        HttpRequestMessage request = new(HttpMethod.Post, "/system-variables")
        {
            Content = JsonContent.Create(new DefineVariableBodyBuilder()
                .WithName(name)
                .WithType("Number")
                .WithInitialValue("1")
                .WithTruthyLabel((string?)null)
                .WithFalsyLabel((string?)null)
                .Build()),
        };
        request.Headers.TryAddWithoutValidation("Idempotency-Key", key);

        return request;
    }

    private static OverlayElementBody SampleLabelBody() => new OverlayElementBodyBuilder()
        .WithKind("Text")
        .WithColor("#9F9F9FD9")
        .WithText("Spec 302")
        .At(0.5m, 0.05m)
        .Sized(0.3m, 0.08m)
        .WithFontSizePx(48)
        .Build();

    /// <summary>Creates and publishes a one-tile layout, for a wall's scene list.</summary>
    private Task<Guid> PublishedLayoutAsync(HttpClient layouts) =>
        LayoutRequests.PublishedLayoutAsync(aspire, layouts, "W302", Fab, CancellationToken.None);

    private async Task<int> CountLayoutsNamedAsync(string name)
    {
        await using var context = await aspire.CreateLayoutCompositionDbContextAsync();
        var fab = FabIdentifier.From(Fab);
        var parsed = LayoutName.From(name);

        return await context.Layouts.CountAsync(candidate => candidate.Fab == fab && candidate.Name == parsed);
    }

    private async Task<int> CountWallsNamedAsync(string name)
    {
        await using var context = await aspire.CreateLayoutCompositionDbContextAsync();
        var fab = FabIdentifier.From(Fab);
        var parsed = WallName.From(name);

        return await context.Walls.CountAsync(candidate => candidate.Fab == fab && candidate.Name == parsed);
    }

    private async Task<int> CountOverlaysNamedAsync(string name)
    {
        await using var context = await aspire.CreateOverlayDesignerDbContextAsync();
        var parsed = OverlayName.From(name);

        return await context.Overlays.CountAsync(candidate => candidate.Name == parsed);
    }

    private static string UniqueName() => $"t302-{Guid.NewGuid():N}"[..16];

    /// <summary>
    /// <c>VariableName</c> must start with a letter and contain only letters,
    /// digits and underscores — no hyphen, unlike the other contexts' names
    /// (matches <c>VariableFabResolutionIntegrationTests.UniqueName</c>).
    /// </summary>
    private static string UniqueVariableName() => $"t302{Guid.NewGuid():N}"[..16];

    private static async Task<string?> TitleOfAsync(HttpResponseMessage response)
    {
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();

        return problem.ValueKind == JsonValueKind.Object && problem.TryGetProperty("title", out var title)
            ? title.GetString()
            : null;
    }

    private async Task<string> DiagnoseAsync(string resource, HttpResponseMessage response) =>
        $"body: {await response.Content.ReadAsStringAsync()}{Environment.NewLine}"
        + $"{resource} log:{Environment.NewLine}{aspire.RecentLogs(resource)}";
}
