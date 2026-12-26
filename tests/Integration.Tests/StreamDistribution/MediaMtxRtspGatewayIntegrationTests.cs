using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using SmartSentinelEye.Integration.Tests.Fixtures;
using SmartSentinelEye.StreamDistribution.Domain.Stream;
using SmartSentinelEye.StreamDistribution.Infrastructure.Gateways;

namespace SmartSentinelEye.Integration.Tests.StreamDistribution;

/// <summary>
/// Spec 309 FR-002, against real MediaMTX: <c>AddPathAsync</c> must be
/// idempotent on the path name — a path MediaMTX already has is success, so
/// a redelivery or a lost response's retry does not throw. Only the
/// "already exists" branch of a 400 is swallowed; a 400 for any other
/// reason still throws, which is what the second fact proves (memory:
/// prove a guard by counterfactual).
/// </summary>
[Collection(AspireCollection.Name)]
public sealed class MediaMtxRtspGatewayIntegrationTests(AspireFixture aspire) : IAsyncLifetime
{
    public async ValueTask InitializeAsync()
    {
        await aspire.ResetMediaMtxAsync();
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Adding_a_path_that_already_exists_succeeds()
    {
        var gateway = NewGateway();
        var path = MediaMtxPath.For(CameraIdentifier.From(Guid.CreateVersion7()));
        const string source = "rtsp://10.0.9.1/h264";

        await gateway.AddPathAsync(path, source, CancellationToken.None);

        await Should.NotThrowAsync(() => gateway.AddPathAsync(path, source, CancellationToken.None));

        var names = await ListMediaMtxPathNamesAsync();
        names.Count(name => name == path.Value).ShouldBe(1);
    }

    [Fact]
    public async Task Adding_a_path_MediaMTX_rejects_for_another_reason_still_throws()
    {
        var gateway = NewGateway();
        var path = MediaMtxPath.For(CameraIdentifier.From(Guid.CreateVersion7()));

        // A source MediaMTX cannot parse as an RTSP URL — a 400 that is not
        // "the path already exists" (it doesn't). FR-002 must not swallow
        // this one: it is the counterfactual proving the fix is scoped to
        // the conflict case, not to every 400 this endpoint can answer.
        await Should.ThrowAsync<HttpRequestException>(
            () => gateway.AddPathAsync(path, "not-a-source", CancellationToken.None));

        var names = await ListMediaMtxPathNamesAsync();
        names.ShouldNotContain(path.Value);
    }

    [Fact]
    public async Task A_path_added_through_the_control_api_is_in_the_runtime_list_on_the_very_next_read()
    {
        var gateway = NewGateway();

        for (var index = 1; index <= 10; index++)
        {
            var path = MediaMtxPath.For(CameraIdentifier.From(Guid.CreateVersion7()));

            await gateway.AddPathAsync(path, $"rtsp://10.0.8.{index}/h264", CancellationToken.None);
            var runtime = await gateway.GetAllPathsHealthAsync(CancellationToken.None);

            runtime.Keys.ShouldContain(path);
        }
    }

    private MediaMtxRtspGateway NewGateway() =>
        new(aspire.CreateMediaMtxApiClient(), NullLogger<MediaMtxRtspGateway>.Instance);

    private async Task<IReadOnlyList<string>> ListMediaMtxPathNamesAsync()
    {
        using var mediaMtx = aspire.CreateMediaMtxApiClient();
        var response = await mediaMtx.GetAsync("/v3/config/paths/list");
        response.EnsureSuccessStatusCode();
        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();
        if (!payload.TryGetProperty("items", out var items))
        {
            return Array.Empty<string>();
        }

        return items.EnumerateArray()
            .Select(item => item.TryGetProperty("name", out var name) ? name.GetString() ?? string.Empty : string.Empty)
            .Where(name => name.Length > 0)
            .ToArray();
    }
}
