using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SmartSentinelEye.Integration.Tests.Builders.CameraCatalog;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.CameraCatalog;

/// <summary>
/// Spec 029 T017 — correcting a camera's address over real HTTP (#1435).
///
/// <para>
/// The concurrency cases are the substance. A change that did not have to say
/// what it was based on would reopen the lost-update hole ADR-0113 closes, and
/// both of the ways that regresses — accepting a stale version, or accepting a
/// missing one — answer 204 and look correct from the caller's side.
/// </para>
/// </summary>
[Collection(AspireCollection.Name)]
public sealed class ChangeCameraAddressIntegrationTests(AspireFixture aspire) : IAsyncLifetime
{
    private const string MunichOperator = "op-3@munich.test";
    private const string OperatorPassword = SeededCredentials.Op3Munich;
    private const string CorrectedUrl = "rtsp://10.0.5.44/h264";

    /// <summary>
    /// The address every camera in this class is registered with, and it must
    /// never equal <see cref="CorrectedUrl"/>.
    ///
    /// <para>
    /// It used to be <c>rtsp://10.0.5.{Random.Shared.Next(2, 250)}/h264</c>,
    /// which draws 44 about once in 248 runs — and 44 is
    /// <see cref="CorrectedUrl"/>. On those runs the first correction submitted
    /// an address the camera already had, which spec 029 makes an idempotent
    /// no-op: it succeeds, raises no event, and <b>does not advance the
    /// version</b>. The version the stale-version test then replayed was still
    /// current, so the server answered <c>204</c> instead of <c>412</c> and the
    /// test failed for a reason that had nothing to do with concurrency.
    /// </para>
    ///
    /// <para>
    /// A constant is the fix because the randomness bought nothing: names are
    /// already unique per registration, and no test here reads the address
    /// expecting variety.
    /// </para>
    /// </summary>
    private const string OriginalUrl = "rtsp://10.0.7.12/h264";

    public async ValueTask InitializeAsync() => await aspire.ResetCameraCatalogAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Correcting_the_address_stores_it_and_advances_the_version()
    {
        using var cameras = await ClientFor(MunichOperator);
        var camera = await RegisterAsync(cameras);
        var version = await VersionOfAsync(cameras, camera);

        var changed = await PatchAsync(cameras, camera, CorrectedUrl, version);

        changed.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var after = await ReadAsync(cameras, camera);
        (await StoredAddressAsync(camera)).ShouldBe(CorrectedUrl);

        // The version has to move, or a second change could quote the first
        // version and succeed — which is the lost update the scheme prevents.
        after.GetProperty("version").GetInt32().ShouldBeGreaterThan(version);
    }

    [Fact]
    public async Task A_stale_version_is_refused_and_the_address_is_untouched()
    {
        using var cameras = await ClientFor(MunichOperator);
        var camera = await RegisterAsync(cameras);
        var version = await VersionOfAsync(cameras, camera);

        (await PatchAsync(cameras, camera, CorrectedUrl, version))
            .StatusCode.ShouldBe(HttpStatusCode.NoContent);

        // The premise, asserted rather than assumed: the correction above has
        // to have *moved* the version, or the "stale" version replayed below is
        // still current and this test proves nothing while appearing to.
        //
        // Not hypothetical. The registration address used to be random and could
        // land on CorrectedUrl, making that first correction an idempotent
        // no-op that leaves the version where it was — a roughly 1-in-248
        // failure that reported itself as "expected 412, got 204" and sent the
        // reader hunting through the concurrency code.
        (await VersionOfAsync(cameras, camera)).ShouldNotBe(version);

        // The same version again — now stale.
        var replayed = await PatchAsync(cameras, camera, "rtsp://10.0.5.99/h264", version);

        replayed.StatusCode.ShouldBe(HttpStatusCode.PreconditionFailed);

        // The code, over the wire. Spec 031 made the code authoritative and the
        // status irrelevant (ADR-0119), so a test asserting only the status now
        // asserts the part that no longer decides anything. The client reads
        // ProblemDetails.title, which is where ApiErrorResults.ToProblem puts
        // the code — if that mapping broke, the handler unit test would still
        // pass and every operator would still be told the wrong thing.
        var problem = JsonDocument.Parse(await replayed.Content.ReadAsStringAsync()).RootElement;
        problem.GetProperty("title").GetString().ShouldBe("CAMERA_VERSION_STALE");

        // FR-010: a rejected change leaves the camera exactly as it was.
        (await StoredAddressAsync(camera)).ShouldBe(CorrectedUrl);
    }

    /// <summary>
    /// 428, not a silent success. A missing precondition must not fall back to
    /// "no concurrency control" — that is the hole ADR-0113 closes, and it
    /// would be invisible from the caller's side.
    /// </summary>
    [Fact]
    public async Task A_change_without_an_If_Match_is_refused()
    {
        using var cameras = await ClientFor(MunichOperator);
        var camera = await RegisterAsync(cameras);

        HttpRequestMessage request = new(HttpMethod.Patch, $"/cameras/{camera}")
        {
            Content = Body(CorrectedUrl),
        };

        var response = await cameras.SendAsync(request);

        response.StatusCode.ShouldBe(HttpStatusCode.PreconditionRequired);
        (await StoredAddressAsync(camera)).ShouldNotBe(CorrectedUrl);
    }

    /// <summary>
    /// FR-005. Retirement is terminal, so a corrected address for hardware that
    /// is gone describes nothing. The refusal originates in the aggregate; this
    /// asserts it survives the whole stack.
    /// </summary>
    [Fact]
    public async Task A_retired_cameras_address_cannot_be_changed()
    {
        using var cameras = await ClientFor(MunichOperator);
        var camera = await RegisterAsync(cameras);

        (await cameras.PostAsync($"/cameras/{camera}/retire", null))
            .StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var version = await VersionOfAsync(cameras, camera);

        (await PatchAsync(cameras, camera, CorrectedUrl, version))
            .StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task An_unusable_address_is_refused_and_the_stored_one_is_unchanged()
    {
        using var cameras = await ClientFor(MunichOperator);
        var camera = await RegisterAsync(cameras);
        var version = await VersionOfAsync(cameras, camera);
        var original = await StoredAddressAsync(camera);

        (await PatchAsync(cameras, camera, "http://not-rtsp.example/stream", version))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        (await StoredAddressAsync(camera)).ShouldBe(original);
    }

    /// <summary>
    /// Spec 438 US2 (#3016). A camera read serves the address as its origin, so a correction is verified against
    /// the column itself, never through <c>GET /cameras/{camera}</c> (an origin assertion there would be
    /// vacuous) and never through the write-scoped address route (which would audit a read per assertion).
    /// </summary>
    private async Task<string> StoredAddressAsync(Guid camera)
    {
        await using var db = await aspire.CreateCameraCatalogDbContextAsync();

        var stored = await db.Database
            .SqlQuery<string>($"""SELECT rtsp_url AS "Value" FROM cameras WHERE camera_id = {camera}""")
            .ToListAsync();

        return stored.ShouldHaveSingleItem();
    }

    private async Task<HttpClient> ClientFor(string username) =>
        await aspire.CreateAuthenticatedClientAsync("camera-catalog", username, OperatorPassword);

    private static JsonContent Body(string rtspUrl) =>
        JsonContent.Create(new PatchCameraBodyBuilder().WithRtspUrl(rtspUrl).Build());

    private static async Task<HttpResponseMessage> PatchAsync(
        HttpClient cameras, Guid camera, string rtspUrl, int expectedVersion)
    {
        HttpRequestMessage request = new(HttpMethod.Patch, $"/cameras/{camera}")
        {
            Content = Body(rtspUrl),
        };

        request.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{expectedVersion}\""));

        return await cameras.SendAsync(request);
    }

    private static async Task<JsonElement> ReadAsync(HttpClient cameras, Guid camera)
    {
        var response = await cameras.GetAsync($"/cameras/{camera}");
        response.EnsureSuccessStatusCode();

        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<int> VersionOfAsync(HttpClient cameras, Guid camera) =>
        (await ReadAsync(cameras, camera)).GetProperty("version").GetInt32();

    private static async Task<Guid> RegisterAsync(HttpClient cameras)
    {
        var name = $"edit-{Guid.CreateVersion7():N}"[..24];

        var body = new RegisterCameraBodyBuilder()
            .WithName(name)
            .WithRtspUrl(OriginalUrl)
            .Build();
        var created = await CameraRequests.RegisterAsync(
            cameras,
            body,
            "/cameras",
            CancellationToken.None);

        created.StatusCode.ShouldBe(HttpStatusCode.Created);

        return await created.Content.ReadFromJsonAsync<Guid>();
    }
}
