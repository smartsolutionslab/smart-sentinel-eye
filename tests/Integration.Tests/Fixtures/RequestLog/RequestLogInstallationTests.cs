using System.IO;

namespace SmartSentinelEye.Integration.Tests.Fixtures.RequestLog;

[Trait("Category", "FixtureLogic")]
public class RequestLogInstallationTests
{
    [Fact]
    public async Task With_no_sink_the_recorder_is_not_installed_and_nothing_is_written()
    {
        using RequestLogRig rig = new(installRecorder: false);

        var lines = await rig.RecordAsync(client => client.GetAsync("https://x.test/cameras"));

        lines.ShouldBeEmpty();
        File.Exists(rig.Sink.Path).ShouldBeFalse();
    }

    [Fact]
    public async Task With_no_sink_the_fixtures_resilience_handler_is_still_applied()
    {
        using RequestLogRig rig = new(HttpStatusCode.ServiceUnavailable, installRecorder: false);

        await rig.Client.GetAsync("https://x.test/cameras");

        rig.Server.Attempts.ShouldBe(4, "the overload that takes a sink keeps the pipeline the one-argument overload always built.");
    }

    [Fact]
    public async Task With_a_sink_the_fixtures_resilience_handler_is_still_applied()
    {
        using RequestLogRig rig = new(HttpStatusCode.ServiceUnavailable);

        await rig.Client.PutAsync("https://x.test/devices/one", new StringContent("{}"));

        rig.Server.Attempts.ShouldBe(4);
    }
}
