using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SmartSentinelEye.Integration.Tests.Builders.CameraCatalog;
using SmartSentinelEye.Integration.Tests.Builders.StreamDistribution;
using SmartSentinelEye.Integration.Tests.Fixtures;
using SmartSentinelEye.StreamDistribution.Domain.Stream;

namespace SmartSentinelEye.Integration.Tests.StreamDistribution;

/// <summary>
/// MediaMTX calls back to StreamDistribution.Api on every WHEP open
/// (FR-007). The endpoint is AllowAnonymous at the routing layer; the
/// handler validates the forwarded bearer + checks scope + checks stream
/// state. These tests hit the endpoint directly with various tokens.
/// </summary>
[Collection(AspireCollection.Name)]
public sealed class WhepAuthIntegrationTests(AspireFixture aspire) : IAsyncLifetime
{
    private const string MunichOperator = "op-3@munich.test";
    private const string OperatorPassword = SeededCredentials.Op3Munich;
    private const string WallBerlinUsername = "wall-berlin";
    private const string WallBerlinPassword = SeededCredentials.WallBerlin;

    private static readonly TimeSpan ProvisionTimeout = TimeSpan.FromSeconds(30);

    public async ValueTask InitializeAsync()
    {
        await aspire.ResetMediaMtxAsync();
        await aspire.ResetStreamDistributionAsync();
        await aspire.ResetCameraCatalogAsync();
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Authorize_without_a_token_returns_401()
    {
        var response = await aspire.StreamDistribution.PostAsJsonAsync(
            "/streams/authorize",
            new AuthorizeStreamBodyBuilder().WithoutToken().WithPath($"cam-{Guid.CreateVersion7()}").Build());

        await AssertStatusAsync(response, HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Authorize_with_an_invalid_path_returns_403()
    {
        var token = await aspire.GetAdminAccessTokenAsync();

        var response = await aspire.StreamDistribution.PostAsJsonAsync(
            "/streams/authorize",
            new AuthorizeStreamBodyBuilder().WithToken(token).WithPath("not-a-cam-guid").Build());

        await AssertStatusAsync(response, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Authorize_with_a_valid_admin_token_returns_200()
    {
        var token = await aspire.GetAdminAccessTokenAsync();

        // Path doesn't need to exist for the auth check; absence falls
        // through to "stream not registered" which is treated as
        // "allow because the WHEP path will 404 later anyway".
        var response = await aspire.StreamDistribution.PostAsJsonAsync(
            "/streams/authorize",
            new AuthorizeStreamBodyBuilder().WithToken(token).WithPath($"cam-{Guid.CreateVersion7()}").Build());

        await AssertStatusAsync(response, HttpStatusCode.OK);
    }

    [Fact]
    public async Task Authorize_with_a_malformed_token_returns_401()
    {
        var response = await aspire.StreamDistribution.PostAsJsonAsync(
            "/streams/authorize",
            new AuthorizeStreamBodyBuilder().WithToken("this-is-not-a-jwt").WithPath($"cam-{Guid.CreateVersion7()}").Build());

        await AssertStatusAsync(response, HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("1")]
    [InlineData("""{"action":"\ud800"}""")]
    public async Task Authorize_with_a_body_that_is_no_request_returns_400(string body)
    {
        using StringContent content = new(body, Encoding.UTF8, "application/json");

        var response = await aspire.StreamDistribution.PostAsync("/streams/authorize", content);

        await AssertStatusAsync(response, HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Authorize_with_a_Bearer_prefix_strips_it_and_validates()
    {
        var token = await aspire.GetAdminAccessTokenAsync();

        var response = await aspire.StreamDistribution.PostAsJsonAsync(
            "/streams/authorize",
            new AuthorizeStreamBodyBuilder().WithToken($"Bearer {token}").WithPath($"cam-{Guid.CreateVersion7()}").Build());

        await AssertStatusAsync(response, HttpStatusCode.OK);
    }

    /// <summary>
    /// The broadest token this hook ever sees, on the action it never grants.
    /// Today nothing but MediaMTX's own refusal of publishers on a path with a
    /// static <c>source</c> stands between a caller and a publish — another
    /// component's configuration file, not this endpoint.
    /// </summary>
    [Fact]
    public async Task Authorize_a_publish_with_a_valid_admin_token_returns_403()
    {
        var token = await aspire.GetAdminAccessTokenAsync();

        var response = await aspire.StreamDistribution.PostAsJsonAsync(
            "/streams/authorize",
            new AuthorizeStreamBodyBuilder().WithToken(token).WithPath($"cam-{Guid.CreateVersion7()}").WithAction("publish").Build());

        await AssertStatusAsync(response, HttpStatusCode.Forbidden);
    }

    /// <summary>
    /// ADR-0171. MediaMTX's control API (paths/list and friends) now reports
    /// through this same hook as the <c>api</c> action, with no stream path
    /// and no bearer — only the Basic-auth password MediaMTX forwards. No
    /// password at all is refused exactly like a missing WHEP token.
    /// </summary>
    [Fact]
    public async Task Authorize_an_api_action_without_a_password_returns_401()
    {
        var response = await aspire.StreamDistribution.PostAsJsonAsync(
            "/streams/authorize",
            new AuthorizeStreamBodyBuilder().WithPath("").WithAction("api").WithoutPassword().Build());

        await AssertStatusAsync(response, HttpStatusCode.Unauthorized);
    }

    /// <summary>
    /// The control for the fact above: the real secret this AppHost injects
    /// into stream-distribution (ADR-0171) is admitted.
    /// </summary>
    [Fact]
    public async Task Authorize_an_api_action_with_the_configured_secret_returns_200()
    {
        var response = await aspire.StreamDistribution.PostAsJsonAsync(
            "/streams/authorize",
            new AuthorizeStreamBodyBuilder().WithPath("").WithAction("api").WithPassword(aspire.MediaMtxApiSecret).Build());

        await AssertStatusAsync(response, HttpStatusCode.OK);
    }

    /// <summary>
    /// A real WHEP viewer's bearer token is not the control-API secret, and
    /// must not be admitted as one just because it is a long, real credential
    /// — the two authorization paths this hook now serves are separate gates.
    /// </summary>
    [Fact]
    public async Task Authorize_an_api_action_with_a_whep_bearer_token_as_the_password_returns_401()
    {
        var token = await aspire.GetAdminAccessTokenAsync();

        var response = await aspire.StreamDistribution.PostAsJsonAsync(
            "/streams/authorize",
            new AuthorizeStreamBodyBuilder().WithPath("").WithAction("api").WithPassword(token).Build());

        await AssertStatusAsync(response, HttpStatusCode.Unauthorized);
    }

    /// <summary>
    /// ADR-0161. A real, single-fab (<c>berlin</c>) token against a real
    /// stream provisioned in <c>munich</c>: a wall or operator holding the
    /// read scope, but not the fab, must not reach the camera's video.
    /// </summary>
    /// <remarks>
    /// Minted via the cached admin-token helper's client (<c>integration-test-persona</c>,
    /// <c>directAccessGrantsEnabled: true</c>), not <c>kiosk-wall</c>: that
    /// client is PKCE-only (<c>directAccessGrantsEnabled: false</c>, by
    /// design — spec 052 wall sign-in never accepts a password directly), so
    /// a resource-owner password grant against it is refused before this
    /// test ever reaches the WHEP hook, on Keycloak's own
    /// <c>unauthorized_client</c>, not on anything this fix touches. The
    /// <c>wall-berlin</c> user's <c>groups</c> claim (the thing actually
    /// under test) is identical however the token was minted.
    /// </remarks>
    [Fact]
    public async Task Authorize_for_a_stream_in_another_fab_is_refused()
    {
        var camera = await RegisterCameraInMunichAsync();
        await WaitForStreamAsync(camera);

        var berlinToken = await aspire.GetAccessTokenAsync(WallBerlinUsername, WallBerlinPassword);

        var response = await aspire.StreamDistribution.PostAsJsonAsync(
            "/streams/authorize",
            new AuthorizeStreamBodyBuilder().WithToken(berlinToken).WithPath($"cam-{camera}").Build());

        // Not merely 403 — Forbidden (scope) and StreamUnavailable are also
        // 403, and a regression that dropped the fab check for one that
        // reused either would still pass a status-only assertion.
        await AssertStatusAndTitleAsync(response, HttpStatusCode.Forbidden, "WHEP_FAB_NOT_AUTHORIZED");
    }

    /// <summary>
    /// The control for the fact above: the same munich stream, a token that
    /// actually names munich, admitted. Without this, a hook that refused
    /// every WHEP open would also satisfy the cross-fab fact.
    /// </summary>
    [Fact]
    public async Task Authorize_for_a_stream_in_the_callers_own_fab_returns_200()
    {
        var camera = await RegisterCameraInMunichAsync();
        await WaitForStreamAsync(camera);

        var munichToken = await aspire.GetAccessTokenAsync(MunichOperator, OperatorPassword);

        var response = await aspire.StreamDistribution.PostAsJsonAsync(
            "/streams/authorize",
            new AuthorizeStreamBodyBuilder().WithToken(munichToken).WithPath($"cam-{camera}").Build());

        await AssertStatusAsync(response, HttpStatusCode.OK);
    }

    /// <summary>
    /// The row stays after a retire, so the refusal does not depend on the
    /// MediaMTX path being gone.
    /// </summary>
    [Fact]
    public async Task Authorize_for_a_retired_stream_in_the_callers_own_fab_returns_403()
    {
        var camera = await RegisterCameraInMunichAsync();
        await WaitForStreamAsync(camera);
        await RetireAsync(camera);

        var munichToken = await aspire.GetAccessTokenAsync(MunichOperator, OperatorPassword);

        var response = await aspire.StreamDistribution.PostAsJsonAsync(
            "/streams/authorize",
            new AuthorizeStreamBodyBuilder().WithToken(munichToken).WithPath($"cam-{camera}").Build());

        await AssertStatusAndTitleAsync(response, HttpStatusCode.Forbidden, "WHEP_STREAM_RETIRED");
    }

    private async Task RetireAsync(Guid camera)
    {
        using var cameras = await aspire.CreateAdminClientAsync("camera-catalog");
        (await cameras.PostAsync($"/cameras/{camera}/retire", null)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var cameraIdentifier = CameraIdentifier.From(camera);
        var deadline = DateTime.UtcNow + ProvisionTimeout;
        while (DateTime.UtcNow < deadline)
        {
            await using var context = await aspire.CreateStreamDistributionDbContextAsync();
            if (await context.Streams.AsNoTracking().AnyAsync(
                    row => row.Camera == cameraIdentifier && row.State == StreamState.Retired))
            {
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(500));
        }

        throw new TimeoutException(
            $"Stream for camera {camera} did not reach Retired within {ProvisionTimeout.TotalSeconds:F0}s.");
    }

    private async Task<Guid> RegisterCameraInMunichAsync()
    {
        using var cameras = await aspire.CreateAuthenticatedClientAsync(
            "camera-catalog", "admin@munich.test", SeededCredentials.AdminMunich);

        var created = await cameras.PostAsJsonAsync(
            "/cameras?fabId=munich",
            new RegisterCameraBodyBuilder()
                .WithName($"Cam-{Guid.NewGuid():N}"[..12])
                .WithRtspUrl($"rtsp://10.0.5.{Random.Shared.Next(2, 250)}/h264")
                .Build());

        created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync());

        return await created.Content.ReadFromJsonAsync<Guid>();
    }

    private async Task WaitForStreamAsync(Guid camera)
    {
        using var streams = await aspire.CreateAuthenticatedClientAsync(
            "stream-distribution", MunichOperator, OperatorPassword);
        var deadline = DateTime.UtcNow + ProvisionTimeout;
        while (DateTime.UtcNow < deadline)
        {
            var response = await streams.GetAsync($"/streams/{camera}");
            if (response.StatusCode == HttpStatusCode.OK)
            {
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(500));
        }

        throw new TimeoutException(
            $"Stream for camera {camera} did not appear within {ProvisionTimeout.TotalSeconds:F0}s.{Environment.NewLine}" +
            $"stream-distribution log:{Environment.NewLine}{aspire.RecentLogs("stream-distribution")}");
    }

    // Asserts the status and, on mismatch, surfaces the response body. The
    // StreamDistribution API runs the developer exception page in the E2E
    // stack, so a 500 body carries the server-side stack — making a CI-only
    // WHEP authorize failure (passes locally) diagnosable from the test log.
    private static async Task AssertStatusAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        if (response.StatusCode == expected)
        {
            return;
        }

        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.ShouldBe(expected,
            $"unexpected status. response body:\n{(body.Length > 4000 ? body[..4000] : body)}");
    }

    /// <summary>
    /// Like <see cref="AssertStatusAsync"/>, plus the problem body's
    /// <c>title</c> — several of this handler's refusals share a status, so
    /// the status alone cannot tell a regression that swapped in a different
    /// one of them from a genuine pass.
    /// </summary>
    private static async Task AssertStatusAndTitleAsync(
        HttpResponseMessage response, HttpStatusCode expectedStatus, string expectedTitle)
    {
        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.ShouldBe(expectedStatus, $"unexpected status. response body:\n{body}");

        var title = JsonElement.Parse(body).GetProperty("title").GetString();
        title.ShouldBe(expectedTitle, $"unexpected problem title. response body:\n{body}");
    }
}
