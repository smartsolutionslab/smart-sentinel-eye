using System.Text.Json;
using SmartSentinelEye.StreamDistribution.Domain.Stream;
using SmartSentinelEye.StreamDistribution.Infrastructure.Gateways;
using SmartSentinelEye.StreamDistribution.Infrastructure.Tests.Fakes;

namespace SmartSentinelEye.StreamDistribution.Infrastructure.Tests.Gateways;

public class MediaMtxRtspGatewayWireSchemeTests
{
    private static readonly MediaMtxPath Path = MediaMtxPath.For(CameraIdentifier.From(Guid.NewGuid()));

    [Theory]
    [InlineData("RTSP://10.0.8.1/h264", "rtsp://10.0.8.1/h264")]
    [InlineData("RtSp://10.0.8.1/h264", "rtsp://10.0.8.1/h264")]
    [InlineData("RTSPS://10.0.8.1/h264", "rtsps://10.0.8.1/h264")]
    [InlineData("rtsp://10.0.8.1/h264", "rtsp://10.0.8.1/h264")]
    [InlineData("RTSP://Admin:PaSs@Cam-A:8554/Stream/H264?Key=Val", "rtsp://Admin:PaSs@Cam-A:8554/Stream/H264?Key=Val")]
    public async Task An_add_sends_the_scheme_in_lower_case_and_everything_else_as_it_was(string source, string onTheWire)
    {
        using RecordingHandler handler = new();

        await Gateway(handler).AddPathAsync(Path, source, CancellationToken.None);

        handler.SourceSent.ShouldBe(onTheWire);
    }

    [Theory]
    [InlineData("RTSP://10.0.8.1/h264", "rtsp://10.0.8.1/h264")]
    [InlineData("RTSP://Admin:PaSs@Cam-A:8554/Stream/H264?Key=Val", "rtsp://Admin:PaSs@Cam-A:8554/Stream/H264?Key=Val")]
    public async Task A_repoint_sends_the_scheme_in_lower_case_and_everything_else_as_it_was(string source, string onTheWire)
    {
        using RecordingHandler handler = new();

        await Gateway(handler).RepointPathAsync(Path, source, CancellationToken.None);

        handler.SourceSent.ShouldBe(onTheWire);
    }

    private static MediaMtxRtspGateway Gateway(HttpMessageHandler handler) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("http://mediamtx.test") }, new CapturingLogger<MediaMtxRtspGateway>());

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public string? SourceSent { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            SourceSent = JsonDocument.Parse(body).RootElement.GetProperty("source").GetString();

            return new HttpResponseMessage(System.Net.HttpStatusCode.OK);
        }
    }
}
