using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SmartSentinelEye.ScenarioSimulator.CameraCatalog;
using SmartSentinelEye.ScenarioSimulator.CameraSim;
using SmartSentinelEye.ScenarioSimulator.Configuration;
using SmartSentinelEye.ScenarioSimulator.Keycloak;
using SmartSentinelEye.ScenarioSimulator.Scenario;
using SmartSentinelEye.ScenarioSimulator.Tests.Fakes;

namespace SmartSentinelEye.ScenarioSimulator.Tests;

public sealed class CameraSimSweepTests
{
    private const string AssetName = "Station 4";
    private const string AssetPath = "station-4";
    private const string ConfigPaths = "/v3/config/paths/";

    private readonly ManualTimeProvider clock = new(DateTimeOffset.UnixEpoch);
    private readonly RecordingLogger<CameraSimSweep> log = new();
    private readonly Dictionary<Guid, CatalogRow> cameras = [];
    private readonly HashSet<string> paths = [with(StringComparer.Ordinal)];
    private HttpStatusCode? catalogRefusesListing;
    private Guid? unreadable;

    public CameraSimSweepTests()
    {
        Catalog = new RigHandler(null, AnswerCatalog);
        CameraSim = new RigHandler(null, AnswerCameraSim);
    }

    private RigHandler Catalog { get; }

    private RigHandler CameraSim { get; }

    [Fact]
    public async Task A_hand_registered_camera_gets_its_stream_back_when_the_simulator_starts()
    {
        Register("Gate North", "rtsp://camera-sim:8554/gate-north");

        await SweepAsync(passes: 1);

        paths.ShouldContain("gate-north");
        Added("gate-north").Body.ShouldContain("Gate North");
    }

    [Fact]
    public async Task Every_camera_gets_its_stream_back_after_camera_sim_alone_restarted()
    {
        Register("Gate North", "rtsp://camera-sim:8554/gate-north");

        await SweepAsync(passes: 2, between: _ => paths.Clear());

        paths.ShouldBe([AssetPath, "gate-north"], ignoreOrder: true);
        AddressReads().ShouldBe(1, "every address read is audited, so the second pass uses what the first one read");
    }

    [Fact]
    public async Task A_stream_that_is_there_is_left_alone()
    {
        Register("Gate North", "rtsp://camera-sim:8554/gate-north");
        paths.UnionWith([AssetPath, "gate-north"]);

        await SweepAsync(passes: 2);

        CameraSim.Requests.ShouldAllBe(request => request.Method == "GET");
    }

    [Fact]
    public async Task A_camera_moved_to_another_simulator_address_plays_there()
    {
        var camera = Register("Gate North", "rtsp://camera-sim:8554/gate-north");

        await SweepAsync(
            passes: 2,
            between: _ => cameras[camera] = new CatalogRow("Gate North", "rtsp://camera-sim:8554/gate-south", Version: 1));

        paths.ShouldContain("gate-south");
    }

    [Fact]
    public async Task The_address_of_a_real_camera_or_a_scenario_camera_is_never_read()
    {
        Register("Real", "rtsp://10.0.5.98/stream");
        Register(AssetName, $"rtsp://camera-sim:8554/{AssetPath}");

        await SweepAsync(passes: 1);

        AddressReads().ShouldBe(0);
        paths.ShouldBe([AssetPath]);
    }

    [Fact]
    public async Task A_camera_in_another_fab_gets_its_stream_back()
    {
        Register("Gate North", "rtsp://camera-sim:8554/gate-north", fab: "dresden");

        await SweepAsync(passes: 1);

        paths.ShouldContain("gate-north");
    }

    [Fact]
    public async Task A_camera_in_another_fab_that_is_named_like_a_scenario_camera_gets_its_stream_back()
    {
        Register(AssetName, "rtsp://camera-sim:8554/gate-north", fab: "dresden");

        await SweepAsync(passes: 1);

        paths.ShouldContain("gate-north");
    }

    [Fact]
    public async Task A_camera_past_the_first_page_of_the_catalog_gets_its_stream_back()
    {
        foreach (var number in Enumerable.Range(0, 200))
        {
            Register($"Real {number}", "rtsp://10.0.5.98/stream");
        }

        Register("Gate North", "rtsp://camera-sim:8554/gate-north");

        await SweepAsync(passes: 1);

        paths.ShouldContain("gate-north");
    }

    [Fact]
    public async Task One_refused_camera_does_not_cost_the_others_their_stream()
    {
        unreadable = Register("Refused", "rtsp://camera-sim:8554/refused");
        Register("Gate North", "rtsp://camera-sim:8554/gate-north");

        await SweepAsync(passes: 1);

        paths.ShouldContain("gate-north");
        log.Entries.ShouldContain(entry => entry.Message.Contains($"{unreadable}"));
    }

    [Fact]
    public async Task A_catalog_that_does_not_answer_is_asked_again_at_the_next_pass()
    {
        Register("Gate North", "rtsp://camera-sim:8554/gate-north");
        catalogRefusesListing = HttpStatusCode.ServiceUnavailable;

        await SweepAsync(passes: 2, between: _ => catalogRefusesListing = null);

        paths.ShouldContain("gate-north");
    }

    private async Task SweepAsync(int passes, Action<int>? between = null)
    {
        var simulator = Options.Create(new SimulatorOptions
        {
            KeycloakUrl = "https://keycloak.test",
            ClientSecret = "stub-secret",
        });
        using KeycloakTokenProvider tokens = new(
            new FakeHttpClientFactory(new HttpClient(new RigHandler(
                null,
                _ => Json("""{"access_token":"stub-token","expires_in":300,"token_type":"Bearer"}""")))),
            simulator,
            TimeProvider.System,
            NullLogger<KeycloakTokenProvider>.Instance);
        using CameraSimSweep sweep = new(
            new CameraCatalogClient(
                new HttpClient(Catalog) { BaseAddress = new Uri("https://cameras.test") },
                tokens,
                simulator,
                NullLogger<CameraCatalogClient>.Instance),
            new CameraSimProvisioner(
                new HttpClient(CameraSim) { BaseAddress = new Uri("http://camera-sim:9997") },
                NullLogger<CameraSimProvisioner>.Instance),
            new ClipLibrary(string.Empty),
            Options.Create(Scenarios()),
            clock,
            log);

        await sweep.StartAsync(CancellationToken.None);
        await PassIsOverAsync();

        for (var pass = 1; pass < passes; pass++)
        {
            between?.Invoke(pass);
            clock.Advance(CameraSimSweep.Interval);
            await PassIsOverAsync();
        }

        await sweep.StopAsync(CancellationToken.None);
    }

    private async Task PassIsOverAsync() =>
        (await clock.WaitForPendingTimersAsync(1, TimeSpan.FromSeconds(30))).ShouldBeTrue();

    private Guid Register(string name, string address, string fab = "munich")
    {
        var camera = Guid.CreateVersion7();
        cameras[camera] = new CatalogRow(name, address, Version: 0, fab);
        return camera;
    }

    private RigRequest Added(string path) =>
        CameraSim.Requests.Single(request => request.Path == $"{ConfigPaths}add/{path}");

    private int AddressReads() =>
        Catalog.Requests.Count(request => request.Path.EndsWith("/address", StringComparison.Ordinal));

    private HttpResponseMessage AnswerCatalog(RigRequest request)
    {
        if (request.Path == "/cameras")
        {
            return catalogRefusesListing is { } refusal ? new HttpResponseMessage(refusal) : Page(request);
        }

        var camera = Guid.Parse(request.Path.Split('/')[2]);
        if (!request.PathAndQuery.EndsWith($"?fabId={cameras[camera].Fab}", StringComparison.Ordinal))
        {
            return new HttpResponseMessage(HttpStatusCode.BadRequest);
        }

        return camera == unreadable
            ? new HttpResponseMessage(HttpStatusCode.Forbidden)
            : Json($$"""{"rtspUrl":"{{cameras[camera].Address}}","version":{{cameras[camera].Version}}}""");
    }

    private HttpResponseMessage Page(RigRequest request)
    {
        var offset = int.Parse(
            request.PathAndQuery[(request.PathAndQuery.IndexOf("offset=", StringComparison.Ordinal) + 7)..],
            System.Globalization.CultureInfo.InvariantCulture);
        var rows = cameras
            .Skip(offset)
            .Take(200)
            .Select(camera =>
                $$"""{"cameraIdentifier":"{{camera.Key}}","version":{{camera.Value.Version}},"fab":"{{camera.Value.Fab}}","name":"{{camera.Value.Name}}","rtspUrl":"{{camera.Value.Origin}}"}""");

        return Json($$"""{"items":[{{string.Join(',', rows)}}],"count":{{cameras.Count}}}""");
    }

    private HttpResponseMessage AnswerCameraSim(RigRequest request)
    {
        var (verb, path) = request.Path[ConfigPaths.Length..].Split('/', 2) switch
        {
            [var first, var rest] => (first, rest),
            _ => throw new InvalidOperationException(request.Path),
        };

        if (verb == "add")
        {
            paths.Add(path);
        }

        return new HttpResponseMessage(paths.Contains(path) ? HttpStatusCode.OK : HttpStatusCode.NotFound);
    }

    private static ScenarioOptions Scenarios() =>
        new()
        {
            Active = ["mill"],
            Scenarios =
            {
                ["mill"] = new ScenarioDefinition
                {
                    Assets =
                    [
                        new AssetDefinition
                        {
                            Key = AssetPath,
                            Name = AssetName,
                            Camera = new CameraDefinition { Path = AssetPath },
                        },
                    ],
                },
            },
        };

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed record CatalogRow(string Name, string Address, int Version, string Fab = "munich")
    {
        public string Origin => new Uri(Address).GetLeftPart(UriPartial.Authority);
    }
}
