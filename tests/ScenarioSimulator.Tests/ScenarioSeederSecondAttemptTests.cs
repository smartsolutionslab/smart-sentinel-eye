using System.Net;
using System.Text;
using SmartSentinelEye.ScenarioSimulator.Scenario;
using SmartSentinelEye.ScenarioSimulator.Tests.Fakes;

namespace SmartSentinelEye.ScenarioSimulator.Tests;

public sealed class ScenarioSeederSecondAttemptTests
{
    private static readonly Guid Wall = Guid.Parse("00000000-0000-0000-0000-0000000000bb");

    [Fact]
    public async Task An_asset_whose_overlay_service_was_too_slow_at_first_is_seeded_after_the_others()
    {
        SeederRig rig = new(overlays: FailFirstOverlay());

        await rig.RunAsync(TwoStations());

        rig.RegisteredCameras.ShouldBe(["station-7", "station-4"]);
        rig.Log.Entries.ShouldNotContain(entry => entry.Message.Contains("could not be seeded", StringComparison.Ordinal));
        rig.Log.Entries.ShouldNotContain(entry => entry.Message.Contains("INCOMPLETE", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_wall_is_created_once_the_late_asset_is_there()
    {
        SeederRig rig = new(
            overlays: FailFirstOverlay(),
            layouts: request => request.Path == "/layouts" ? Json($"\"{Wall}\"") : new HttpResponseMessage(HttpStatusCode.OK));

        await rig.RunAsync(TwoStations());

        rig.Layouts.Requests.Count(request => request is { Method: "POST", Path: "/layouts" }).ShouldBe(1);
    }

    [Fact]
    public async Task An_overlay_the_first_attempt_created_after_all_is_taken_over()
    {
        var existing = Guid.CreateVersion7();
        var attempts = 0;
        SeederRig rig = new(overlays: request => request switch
        {
            { Method: "POST", Path: "/overlays" } when request.Property("name") == "rolling-mill-station-4" =>
                attempts++ == 0
                    ? throw new HttpRequestException("did not answer in time")
                    : new HttpResponseMessage(HttpStatusCode.Conflict),
            { Method: "GET" } => Json(
                $$"""
                {"chains":[{"overlayIdentifier":"{{existing}}","version":0,"name":"rolling-mill-station-4",
                "revisions":[{"revisionNumber":1,"state":"Draft"}]}]}
                """),
            _ => null,
        });

        await rig.RunAsync(TwoStations());

        rig.Correlation.CompleteTiles("rolling-mill").Select(tile => tile.Overlay)
            .ShouldBe([existing, SeederRig.Overlay], ignoreOrder: true);
        rig.Overlays.Requests.ShouldContain(request => request.Path == $"/overlays/{existing}/revisions/1/publish");
    }

    [Fact]
    public async Task An_asset_that_fails_twice_is_not_tried_a_third_time()
    {
        SeederRig rig = new(cameras: request =>
            request.Property("name") == "station-4" ? throw new HttpRequestException("catalog unreachable") : null);

        await rig.RunAsync(TwoStations());

        rig.RegisteredCameras.ShouldBe(["station-4", "station-7", "station-4"]);
        rig.Log.Entries.Count(entry => entry.Message.Contains("could not be seeded", StringComparison.Ordinal)).ShouldBe(1);
        rig.Log.Entries.ShouldContain(entry =>
            entry.Message.StartsWith("Seeding finished INCOMPLETE: 1 step(s) failed.", StringComparison.Ordinal));
    }

    private static Func<RigRequest, HttpResponseMessage?> FailFirstOverlay()
    {
        var attempts = 0;
        return request => request is { Method: "POST", Path: "/overlays" } && attempts++ == 0
            ? throw new HttpRequestException("did not answer in time")
            : null;
    }

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static ScenarioOptions TwoStations() => new()
    {
        Active = ["rolling-mill"],
        Scenarios = new Dictionary<string, ScenarioDefinition>
        {
            ["rolling-mill"] = new()
            {
                Name = "Rolling Mill",
                Wall = new WallDefinition { Name = "rolling-mill-wall", Rows = 1, Cols = 2 },
                Assets = [Asset("station-4", col: 0), Asset("station-7", col: 1)],
            },
        },
    };

    private static AssetDefinition Asset(string key, int col) => new()
    {
        Key = key,
        Name = key,
        Camera = new CameraDefinition { Path = key, Clip = $"{key}.mp4" },
        Overlay = new OverlayDefinition { Label = key, X = 0.1, Y = 0.05, Width = 0.8, Height = 0.18, FontSize = 24 },
        Tile = new TileDefinition { Row = 0, Col = col },
    };
}
