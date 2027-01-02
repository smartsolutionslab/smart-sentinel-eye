using System.Text.Json;
using SmartSentinelEye.Integration.Tests.Builders.CameraCatalog;
using SmartSentinelEye.Integration.Tests.Builders.LayoutComposition;

namespace SmartSentinelEye.Integration.Tests.Fixtures;

/// <summary>
/// Sends a mutating layout request with the <c>If-Match</c> precondition the
/// API now requires (ADR-0113 Layer 1). Reads the chain's current version
/// first, so a test that is not specifically about staleness does not have to
/// track versions by hand.
///
/// <para>
/// A test that *is* about staleness should send a version of its own rather
/// than use these helpers — they always send the current one, so they can
/// never provoke a 409.
/// </para>
/// </summary>
internal static class LayoutRequests
{
    /// <summary>
    /// Registers a real camera and returns its identifier, for tests that need
    /// a tile.
    ///
    /// <para>
    /// Required since spec 017 FR-014: a tile's camera must exist and be in
    /// the layout's fab. Before that, every layout test invented a
    /// <c>Guid.CreateVersion7()</c> and nothing checked it — the link was
    /// soft. Making it hard is the point of FR-014, and the cost is that a
    /// test wanting a layout must first want a camera.
    /// </para>
    ///
    /// <para>
    /// Defaults to munich because the seeded <c>admin</c> these tests use
    /// holds exactly that fab — and for any other fab it has to switch
    /// principals, because admin registering into dresden is a 403 by the very
    /// rule spec 015 introduced.
    /// </para>
    /// </summary>
    internal static async Task<Guid> RegisterCameraAsync(
        AspireFixture aspire, string fab = "munich")
    {
        using var cameras = fab == "munich"
            ? await aspire.CreateAdminClientAsync("camera-catalog")
            : await aspire.CreateAuthenticatedClientAsync(
                "camera-catalog", "admin-multi@smart-sentinel-eye.test", SeededCredentials.AdminMulti);

        var body = new RegisterCameraBodyBuilder()
            .WithName($"Cam-{Guid.NewGuid():N}"[..12])
            .WithRtspUrl($"rtsp://10.0.5.{Random.Shared.Next(2, 250)}/h264")
            .Build();
        var created = await CameraRequests.RegisterAsync(
            cameras,
            body,
            fab == "munich" ? "/cameras" : $"/cameras?fabId={fab}",
            CancellationToken.None);
        created.EnsureSuccessStatusCode();

        return await created.Content.ReadFromJsonAsync<Guid>();
    }

    internal static async Task<Guid> PublishedLayoutAsync(
        AspireFixture aspire,
        HttpClient layouts,
        string namePrefix,
        string fab,
        CancellationToken cancellationToken)
    {
        var name = $"{namePrefix}-{Guid.NewGuid():N}"[..16];
        var camera = await RegisterCameraAsync(aspire, fab);

        return await PublishLayoutAsync(layouts, camera, name, fab, cancellationToken);
    }

    internal static async Task<Guid> PublishLayoutAsync(
        HttpClient layouts,
        Guid camera,
        string name,
        string fab,
        CancellationToken cancellationToken)
    {
        var body = new CreateLayoutBodyBuilder()
            .WithName(name)
            .WithTiles(new LayoutTileBodyBuilder().WithCamera(camera).Build())
            .Build();
        var created = await layouts.PostAsJsonAsync(
            "/layouts" + (fab == "munich" ? "" : $"?fabId={fab}"),
            body,
            cancellationToken);
        created.EnsureSuccessStatusCode();
        var layoutIdentifier = await created.Content.ReadFromJsonAsync<Guid>(cancellationToken);

        var published = await PostAsync(layouts, layoutIdentifier, "revisions/1/publish");
        published.EnsureSuccessStatusCode();

        return layoutIdentifier;
    }

    internal static Task<HttpResponseMessage> CreateWallAsync(
        HttpClient layouts,
        string name,
        IReadOnlyList<Guid> scenes,
        string? key,
        CancellationToken cancellationToken)
    {
        var body = new CreateWallBodyBuilder().WithName(name).WithScenes([.. scenes]).Build();
        HttpRequestMessage request = new(HttpMethod.Post, "/walls")
        {
            Content = JsonContent.Create(body),
        };
        if (key is not null)
        {
            request.Headers.TryAddWithoutValidation("Idempotency-Key", key);
        }

        return layouts.SendAsync(request, cancellationToken);
    }

    internal static async Task<int> VersionAsync(HttpClient layouts, Guid layoutIdentifier)
    {
        var fetched = await layouts.GetAsync($"/layouts/{layoutIdentifier}");
        fetched.EnsureSuccessStatusCode();
        var payload = await fetched.Content.ReadFromJsonAsync<JsonElement>();

        return payload.GetProperty("version").GetInt32();
    }

    internal static async Task<HttpResponseMessage> PostAsync(
        HttpClient layouts, Guid layoutIdentifier, string relativeUrl)
    {
        HttpRequestMessage request = new(HttpMethod.Post, $"/layouts/{layoutIdentifier}/{relativeUrl}");
        await AddPreconditionAsync(request, layouts, layoutIdentifier);

        return await layouts.SendAsync(request);
    }

    internal static async Task<HttpResponseMessage> PatchAsync(
        HttpClient layouts, Guid layoutIdentifier, string relativeUrl, object body)
    {
        HttpRequestMessage request = new(HttpMethod.Patch, $"/layouts/{layoutIdentifier}/{relativeUrl}")
        {
            Content = JsonContent.Create(body),
        };
        await AddPreconditionAsync(request, layouts, layoutIdentifier);

        return await layouts.SendAsync(request);
    }

    private static async Task AddPreconditionAsync(
        HttpRequestMessage request, HttpClient layouts, Guid layoutIdentifier)
    {
        var version = await VersionAsync(layouts, layoutIdentifier);
        request.Headers.TryAddWithoutValidation("If-Match", $"\"{version}\"");
    }
}
