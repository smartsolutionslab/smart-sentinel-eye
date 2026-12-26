using System.Net;
using SmartSentinelEye.StreamDistribution.Domain.Stream;
using SmartSentinelEye.StreamDistribution.Infrastructure.Gateways;
using SmartSentinelEye.StreamDistribution.Infrastructure.Tests.Fakes;

namespace SmartSentinelEye.StreamDistribution.Infrastructure.Tests.Gateways;

public class MediaMtxRtspGatewayAddOutcomeTests
{
    private const string Source = "rtsp://10.0.8.1/h264";

    private static readonly MediaMtxPath Path = MediaMtxPath.For(CameraIdentifier.From(Guid.NewGuid()));

    private readonly CapturingLogger<MediaMtxRtspGateway> logger = new();

    [Fact]
    public async Task An_add_mediamtx_accepts_reports_the_path_as_created()
    {
        var registration = await GatewayOver(addAnswer: HttpStatusCode.OK, getAnswer: HttpStatusCode.NotFound)
            .AddPathAsync(Path, Source, CancellationToken.None);

        registration.ShouldBe(PathRegistration.Created);
    }

    [Fact]
    public async Task An_add_refused_for_a_path_that_exists_reports_the_path_as_already_registered()
    {
        var registration = await GatewayOver(addAnswer: HttpStatusCode.BadRequest, getAnswer: HttpStatusCode.OK)
            .AddPathAsync(Path, Source, CancellationToken.None);

        registration.ShouldBe(PathRegistration.AlreadyRegistered);
    }

    [Fact]
    public async Task An_add_refused_for_a_path_that_does_not_exist_is_not_reported_as_already_registered()
    {
        var gateway = GatewayOver(addAnswer: HttpStatusCode.BadRequest, getAnswer: HttpStatusCode.NotFound);

        var failure = await Should.ThrowAsync<HttpRequestException>(
            () => gateway.AddPathAsync(Path, Source, CancellationToken.None));

        failure.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    private MediaMtxRtspGateway GatewayOver(HttpStatusCode addAnswer, HttpStatusCode getAnswer) =>
        new(
            new HttpClient(new StubHandler(addAnswer, getAnswer)) { BaseAddress = new Uri("http://mediamtx.test") },
            logger);

    private sealed class StubHandler(HttpStatusCode addAnswer, HttpStatusCode getAnswer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(request.Method == HttpMethod.Post ? addAnswer : getAnswer));
    }
}
