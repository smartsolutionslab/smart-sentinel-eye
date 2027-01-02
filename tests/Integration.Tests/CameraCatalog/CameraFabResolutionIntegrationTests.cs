using System.Net.Http.Headers;
using System.Text.Json;
using SmartSentinelEye.Integration.Tests.Builders.CameraCatalog;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.CameraCatalog;

/// <summary>
/// Spec 015 T022 — the fab decision table for the cameras API, over real HTTP.
/// Covers SC-002 and SC-004.
///
/// <para>
/// <c>FabResolutionTests</c> drives the same table with synthetic principals,
/// but nothing else proves a real Keycloak token reaches these endpoints with
/// the groups claim intact. Mirrors <c>RuleFabResolutionIntegrationTests</c>
/// and <c>VariableFabResolutionIntegrationTests</c>, which exist for the same
/// reason on their own APIs.
/// </para>
///
/// <para>
/// Narrower than the sibling suites, and not by choice: <c>CameraCatalog</c>
/// exposes only <c>POST /cameras</c> and <c>GET /cameras</c>. There is no
/// read-by-name, so the "another fab's camera is indistinguishable from one
/// that never existed" row and the ambiguity row have no endpoint to drive —
/// FR-006 and FR-010 were withdrawn for that reason, and the endpoints are
/// tracked as #1435.
/// </para>
/// </summary>
[Collection(AspireCollection.Name)]
public sealed class CameraFabResolutionIntegrationTests(AspireFixture aspire) : IAsyncLifetime
{
    private const string MultiFabAdmin = "admin-multi@smart-sentinel-eye.test";
    private const string MultiFabAdminPassword = SeededCredentials.AdminMulti;
    private const string DresdenAdmin = "admin@dresden.test";
    private const string DresdenAdminPassword = SeededCredentials.AdminDresden;
    private const string DresdenOperator = "op-dresden@dresden.test";
    private const string DresdenOperatorPassword = SeededCredentials.OpDresden;
    private const string MultiFabOperator = "op-multi@smart-sentinel-eye.test";
    private const string MultiFabOperatorPassword = SeededCredentials.OpMulti;

    public async ValueTask InitializeAsync() => await aspire.ResetCameraCatalogAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task A_multi_fab_admin_registering_without_naming_a_fab_is_refused()
    {
        // Not inferred, and not tie-broken: either would file the camera under
        // a fab the operator never chose (ADR-0114).
        using var cameras = await ClientFor(MultiFabAdmin, MultiFabAdminPassword);

        var refused = await CameraRequests.RegisterAsync(
            cameras,
            Body(UniqueName()),
            "/cameras",
            CancellationToken.None);

        refused.StatusCode.ShouldBe(HttpStatusCode.BadRequest, await BodyAsync(refused));
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("title").GetString().ShouldBe("CAMERA_FAB_REQUIRED");
    }

    [Fact]
    public async Task A_multi_fab_admin_naming_one_of_their_fabs_is_accepted()
    {
        using var cameras = await ClientFor(MultiFabAdmin, MultiFabAdminPassword);
        var name = UniqueName();

        var created = await CameraRequests.RegisterAsync(
            cameras,
            Body(name),
            "/cameras?fabId=dresden",
            CancellationToken.None);
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await BodyAsync(created));

        (await FabOfAsync(cameras, name)).ShouldBe("dresden");
    }

    [Fact]
    public async Task Naming_a_fab_the_caller_does_not_hold_is_refused()
    {
        // The dresden-only admin against munich: 403, not 404. Nothing is
        // hidden — the caller named a fab, and the answer is about the fab.
        using var cameras = await ClientFor(DresdenAdmin, DresdenAdminPassword);

        var refused = await CameraRequests.RegisterAsync(
            cameras,
            Body(UniqueName()),
            "/cameras?fabId=munich",
            CancellationToken.None);

        refused.StatusCode.ShouldBe(HttpStatusCode.Forbidden, await BodyAsync(refused));
        (await refused.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("title").GetString().ShouldBe("RESOURCE_FAB_NOT_AUTHORIZED");
    }

    [Fact]
    public async Task A_single_fab_admin_has_dresden_inferred_not_the_default()
    {
        using var cameras = await ClientFor(DresdenAdmin, DresdenAdminPassword);
        var name = UniqueName();

        var created = await CameraRequests.RegisterAsync(
            cameras,
            Body(name),
            "/cameras",
            CancellationToken.None);
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await BodyAsync(created));

        // dresden, not munich. Everything else in the system defaults to
        // munich, so a broken inference that fell back to the default would
        // pass against a munich admin and only fail here.
        (await FabOfAsync(cameras, name)).ShouldBe("dresden");
    }

    [Fact]
    public async Task The_listing_spans_every_fab_the_caller_holds()
    {
        // FR-005, and the asymmetry with the write path: a read does not have
        // to choose.
        using var cameras = await ClientFor(MultiFabAdmin, MultiFabAdminPassword);
        var inMunich = UniqueName();
        var inDresden = UniqueName();

        (await cameras.PostAsJsonAsync("/cameras?fabId=munich", Body(inMunich)))
            .StatusCode.ShouldBe(HttpStatusCode.Created);
        (await cameras.PostAsJsonAsync("/cameras?fabId=dresden", Body(inDresden)))
            .StatusCode.ShouldBe(HttpStatusCode.Created);

        using var reader = await ClientFor(MultiFabOperator, MultiFabOperatorPassword);
        var names = await NamesAsync(reader);

        names.ShouldContain(inMunich);
        names.ShouldContain(inDresden);
    }

    [Fact]
    public async Task The_listing_omits_a_fab_the_caller_does_not_hold()
    {
        using var owner = await ClientFor(MultiFabAdmin, MultiFabAdminPassword);
        var inMunich = UniqueName();
        (await owner.PostAsJsonAsync("/cameras?fabId=munich", Body(inMunich)))
            .StatusCode.ShouldBe(HttpStatusCode.Created);

        using var outsider = await ClientFor(DresdenOperator, DresdenOperatorPassword);

        (await NamesAsync(outsider)).ShouldNotContain(inMunich);
    }

    [Fact]
    public async Task A_multi_fab_admin_naming_the_cameras_fab_renames_corrects_and_retires_it()
    {
        using var cameras = await ClientFor(MultiFabAdmin, MultiFabAdminPassword);
        var camera = await RegisterInAsync(cameras, "dresden", UniqueName());
        var renamed = UniqueName();
        const string corrected = "rtsp://10.0.5.44:8554/h264";

        (await SendCorrectionAsync(cameras, camera, HttpMethod.Patch, new PatchCameraBodyBuilder().WithName(renamed).Build(), "dresden"))
            .StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await SendCorrectionAsync(cameras, camera, HttpMethod.Patch, new PatchCameraBodyBuilder().WithRtspUrl(corrected).Build(), "dresden"))
            .StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await SendCorrectionAsync(cameras, camera, HttpMethod.Post, null, "dresden", "/retire"))
            .StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var read = await cameras.GetAsync($"/cameras/{camera}");
        read.StatusCode.ShouldBe(HttpStatusCode.OK, await BodyAsync(read));
        var body = await read.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("name").GetString().ShouldBe(renamed);
        body.GetProperty("rtspUrl").GetString().ShouldBe("rtsp://10.0.5.44:8554");
        body.GetProperty("status").GetString().ShouldBe("Decommissioned");
        body.GetProperty("fab").GetString().ShouldBe("dresden");
    }

    [Fact]
    public async Task A_multi_fab_admin_naming_no_fab_cannot_rename_correct_or_retire_a_camera()
    {
        using var cameras = await ClientFor(MultiFabAdmin, MultiFabAdminPassword);
        var camera = await RegisterInAsync(cameras, "dresden", UniqueName());

        var renameBody = new PatchCameraBodyBuilder().WithName(UniqueName()).Build();
        var correctBody = new PatchCameraBodyBuilder().WithRtspUrl("rtsp://10.0.5.45/h264").Build();
        var rename = await SendCorrectionAsync(cameras, camera, HttpMethod.Patch, renameBody, null);
        var correct = await SendCorrectionAsync(cameras, camera, HttpMethod.Patch, correctBody, null);
        var retire = await SendCorrectionAsync(cameras, camera, HttpMethod.Post, null, null, "/retire");

        foreach (var refused in new[] { rename, correct, retire })
        {
            refused.StatusCode.ShouldBe(HttpStatusCode.BadRequest, await BodyAsync(refused));
            var problem = await refused.Content.ReadFromJsonAsync<JsonElement>();
            problem.GetProperty("title").GetString().ShouldBe("CAMERA_FAB_REQUIRED");
        }
    }

    private async Task<HttpClient> ClientFor(string username, string password) =>
        await aspire.CreateAuthenticatedClientAsync("camera-catalog", username, password);

    private static RegisterCameraBody Body(string name) => new RegisterCameraBodyBuilder()
        .WithName(name)
        .WithRtspUrl($"rtsp://10.0.5.{Random.Shared.Next(2, 250)}/h264")
        .Build();

    private static async Task<string[]> NamesAsync(HttpClient cameras)
    {
        var listed = await cameras.GetAsync("/cameras?limit=200");
        listed.EnsureSuccessStatusCode();
        var page = await listed.Content.ReadFromJsonAsync<JsonElement>();

        return [.. page.GetProperty("items").EnumerateArray()
            .Select(row => row.GetProperty("name").GetString()!)];
    }

    /// <summary>
    /// Read back through the listing, because there is no read-by-name
    /// endpoint (#1435). The fab on the row is what FR-013 puts there.
    /// </summary>
    private static async Task<string> FabOfAsync(HttpClient cameras, string name)
    {
        var listed = await cameras.GetAsync("/cameras?limit=200");
        listed.EnsureSuccessStatusCode();
        var page = await listed.Content.ReadFromJsonAsync<JsonElement>();

        return page.GetProperty("items").EnumerateArray()
            .Single(row => row.GetProperty("name").GetString() == name)
            .GetProperty("fab").GetString()!;
    }

    private static async Task<Guid> RegisterInAsync(HttpClient cameras, string fab, string name)
    {
        var created = await CameraRequests.RegisterAsync(
            cameras,
            Body(name),
            $"/cameras?fabId={fab}",
            CancellationToken.None);
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync());

        return await created.Content.ReadFromJsonAsync<Guid>();
    }

    /// <summary>
    /// PATCH carries the version read from the camera in If-Match (ADR-0113);
    /// retire takes none. The fab rides the query string, or is absent.
    /// </summary>
    private static async Task<HttpResponseMessage> SendCorrectionAsync(
        HttpClient cameras,
        Guid camera,
        HttpMethod method,
        object? body,
        string? fab,
        string suffix = "")
    {
        var query = fab is null ? string.Empty : $"?fabId={fab}";
        HttpRequestMessage request = new(method, $"/cameras/{camera}{suffix}{query}");
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
            var current = await cameras.GetAsync($"/cameras/{camera}");
            current.EnsureSuccessStatusCode();
            var version = (await current.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("version").GetInt32();
            request.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{version}\""));
        }

        return await cameras.SendAsync(request);
    }

    private static string UniqueName() => $"Cam-{Guid.NewGuid():N}"[..12];

    private async Task<string> BodyAsync(HttpResponseMessage response) =>
        $"body: {await response.Content.ReadAsStringAsync()}{Environment.NewLine}" +
        $"camera-catalog log:{Environment.NewLine}{aspire.RecentLogs("camera-catalog")}";
}
