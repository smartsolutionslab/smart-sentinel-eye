using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Polly.CircuitBreaker;
using Polly.Timeout;
using SmartSentinelEye.LayoutComposition.Domain.Layout;
using SmartSentinelEye.LayoutComposition.Infrastructure.Cameras;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.LayoutComposition.Infrastructure.Tests;

public class CameraCatalogFabGuardTests
{
    private static readonly FabIdentifier Munich = FabIdentifier.From("munich");

    private static readonly CameraIdentifier Camera = CameraIdentifier.From(Guid.CreateVersion7());

    public static TheoryData<string, Exception> NoAnswer => new()
    {
        { "timed out", new TimeoutRejectedException() },
        { "circuit open", new BrokenCircuitException() },
        { "refused connection", new HttpRequestException("Connection refused") },
    };

    [Theory]
    [MemberData(nameof(NoAnswer))]
    public async Task A_camera_catalog_that_gives_no_answer_is_reported_as_none(string why, Exception failure)
    {
        var outside = await AskAsync(() => throw failure);

        outside.HasValue.ShouldBeFalse(why);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task A_failing_camera_catalog_is_reported_as_none(HttpStatusCode status)
    {
        var outside = await AskAsync(() => new HttpResponseMessage(status));

        outside.HasValue.ShouldBeFalse();
    }

    // Trying again later does not help here, so it must not be answered as an outage.
    [Fact]
    public async Task A_camera_catalog_that_refuses_the_caller_is_not_reported_as_an_outage()
    {
        await Should.ThrowAsync<HttpRequestException>(() => AskAsync(() => new HttpResponseMessage(HttpStatusCode.Forbidden)));
    }

    [Fact]
    public async Task A_caller_who_gives_up_is_not_reported_as_an_outage()
    {
        await Should.ThrowAsync<OperationCanceledException>(() => AskAsync(() => throw new OperationCanceledException()));
    }

    [Fact]
    public async Task A_camera_that_is_not_in_the_fab_is_named()
    {
        var outside = await AskAsync(() => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"items":[]}""", Encoding.UTF8, "application/json"),
        });

        outside.Value.ShouldBe([Camera]);
    }

    // Retiring a first-page camera between two page requests moves every later row up by one, past the next offset.
    [Fact]
    public async Task A_camera_skipped_because_another_retired_between_two_pages_is_not_named()
    {
        List<Guid> catalog = [.. Enumerable.Range(0, 200).Select(_ => Guid.CreateVersion7()), Camera.Value];
        using PagedCameraCatalog handler = new(catalog, afterFirstRequest: () => catalog.RemoveAt(0));
        using HttpClient client = new(handler) { BaseAddress = new Uri("http://camera-catalog") };
        CameraCatalogFabGuard guard = new(client, NullLogger<CameraCatalogFabGuard>.Instance);

        var outside = await guard.CamerasOutsideFabAsync(Munich, [Camera], CancellationToken.None);

        outside.Value.ShouldBeEmpty();
    }

    private sealed class PagedCameraCatalog(List<Guid> catalog, Action afterFirstRequest) : HttpMessageHandler
    {
        private bool answeredOnce;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var query = request.RequestUri!.Query.TrimStart('?').Split('&').Select(pair => pair.Split('='))
                .ToDictionary(pair => pair[0], pair => pair[1]);
            var page = catalog
                .Skip(int.Parse(query["offset"], CultureInfo.InvariantCulture))
                .Take(int.Parse(query["limit"], CultureInfo.InvariantCulture))
                .Select(camera => new { cameraIdentifier = camera })
                .ToArray();
            if (!answeredOnce)
            {
                answeredOnce = true;
                afterFirstRequest();
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { items = page }) });
        }
    }

    private static async Task<Option<IReadOnlyList<CameraIdentifier>>> AskAsync(Func<HttpResponseMessage> answer)
    {
        using ScriptedCameraCatalog handler = new(answer);
        using HttpClient client = new(handler) { BaseAddress = new Uri("http://camera-catalog") };
        CameraCatalogFabGuard guard = new(client, NullLogger<CameraCatalogFabGuard>.Instance);

        return await guard.CamerasOutsideFabAsync(Munich, [Camera], CancellationToken.None);
    }

    private sealed class ScriptedCameraCatalog(Func<HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Yield();
            return answer();
        }
    }
}
