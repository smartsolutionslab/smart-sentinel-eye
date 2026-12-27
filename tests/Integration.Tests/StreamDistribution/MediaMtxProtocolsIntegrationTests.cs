using System.Net.Http.Json;
using System.Text.Json;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.StreamDistribution;

[Collection(AspireCollection.Name)]
public sealed class MediaMtxProtocolsIntegrationTests(AspireFixture aspire)
{
    // Asked of the running server: it opens a protocol its file does not mention.
    [Fact]
    public async Task The_media_server_listens_only_for_the_protocols_in_use()
    {
        using var client = aspire.CreateMediaMtxApiClient();

        var settings = await client.GetFromJsonAsync<Dictionary<string, JsonElement>>("/v3/config/global/get");

        string[] protocols = ["rtsp", "webrtc", "rtmp", "hls", "srt", "moq"];
        protocols.Where(protocol => settings![protocol].GetBoolean()).ShouldBe(["rtsp", "webrtc"]);
    }
}
