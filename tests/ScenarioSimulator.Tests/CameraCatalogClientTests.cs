using System.Globalization;
using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SmartSentinelEye.ScenarioSimulator.CameraCatalog;
using SmartSentinelEye.ScenarioSimulator.Configuration;
using SmartSentinelEye.ScenarioSimulator.Keycloak;
using SmartSentinelEye.ScenarioSimulator.Tests.Fakes;

namespace SmartSentinelEye.ScenarioSimulator.Tests;

/// <summary>
/// The read-back correlates an already-registered camera to its wall tile, and
/// it used to look in one page.
///
/// <para>
/// <b>The failure was worse than silence.</b> Asking for one page of 200 — the
/// largest the catalog serves — and searching it by name meant a camera past the
/// two-hundredth was reported "not present in the catalog listing": a false
/// statement about the catalogue, logged as a read-back failure, with the tile
/// correlation lost. The constitution targets 250 cameras per deployment,
/// shared across its fabs (ADR-0159), so a single fab at scale can already
/// reach it.
/// </para>
///
/// <para>
/// <b>And nothing could have caught it by reading the code.</b> The seeder's
/// page record carried only <c>Items</c>, so the "there is more" signal was not
/// ignored — it was inexpressible. That is why the first test below asserts on
/// the requests rather than only on the answer.
/// </para>
/// </summary>
public class CameraCatalogClientTests
{
    private const int PageSize = 200;

    [Fact]
    public async Task A_camera_past_the_first_page_is_still_found()
    {
        var catalog = Catalog(total: 250, wanted: "camera-241", wantedAt: 240);

        var found = await ReadBackAsync(catalog, "camera-241");

        found.ShouldNotBeNull(
            "the camera exists; before this it was reported absent because it sat past the "
            + "largest page the catalog will serve");
    }

    /// <summary>
    /// **The requests, not just the answer.** A client that happened to find the
    /// camera because a stub returned everything in one page would pass the test
    /// above while still being unable to walk. This pins the walk.
    /// </summary>
    [Fact]
    public async Task The_walk_continues_past_the_page_the_catalog_will_serve()
    {
        var catalog = Catalog(total: 250, wanted: "camera-241", wantedAt: 240);

        await ReadBackAsync(catalog, "camera-241");

        catalog.Queries.ShouldBe([
            $"/cameras?limit={PageSize}&offset=0&fabId=munich",
            $"/cameras?limit={PageSize}&offset={PageSize}&fabId=munich",
        ]);
    }

    /// <summary>
    /// Raising the page size is not the fix: the catalog <b>refuses</b> anything
    /// above its maximum rather than clamping, so a larger request is an error
    /// and not a bigger page.
    /// </summary>
    [Fact]
    public async Task No_request_asks_for_more_than_the_catalog_will_serve()
    {
        var catalog = Catalog(total: 250, wanted: "camera-241", wantedAt: 240);

        await ReadBackAsync(catalog, "camera-241");

        catalog.Queries.ShouldAllBe(query => query.Contains($"limit={PageSize}"));
    }

    [Fact]
    public async Task A_camera_on_the_first_page_costs_one_request()
    {
        var catalog = Catalog(total: 250, wanted: "camera-007", wantedAt: 6);

        var found = await ReadBackAsync(catalog, "camera-007");

        found.ShouldNotBeNull();
        catalog.Queries.Count.ShouldBe(1, "the walk stops at the match rather than reading on");
    }

    [Fact]
    public async Task A_camera_that_is_genuinely_absent_is_reported_absent()
    {
        var catalog = Catalog(total: 250, wanted: "never-registered", wantedAt: -1);

        var found = await ReadBackAsync(catalog, "never-registered");

        found.ShouldBeNull();
    }

    /// <summary>
    /// **A count that outruns the rows must not spin forever.** A camera retired
    /// between two requests leaves the reported total above what the pages will
    /// yield; the walk ends on the empty page rather than on the arithmetic.
    /// </summary>
    [Fact]
    public async Task A_count_larger_than_the_rows_ends_the_walk_rather_than_looping()
    {
        // Claims 500, serves 250. Without the empty-page guard the offset never
        // reaches the count and this never returns.
        var catalog = Catalog(total: 250, wanted: "never-registered", wantedAt: -1, reportedCount: 500);

        var found = await ReadBackAsync(catalog, "never-registered");

        found.ShouldBeNull();
        catalog.Queries.Count.ShouldBe(3, "two pages of rows, then the empty page that stops it");
    }

    [Fact]
    public async Task A_read_back_the_catalog_refuses_degrades_to_an_unknown_identifier_rather_than_throwing()
    {
        StubHandler catalog = new(_ => new HttpResponseMessage(HttpStatusCode.Forbidden));

        var found = await ReadBackAsync(catalog, "camera-007");

        found.ShouldBeNull("a 403 on the list must degrade to 'identifier unknown', not stop the host");
        catalog.Queries.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_camera_is_registered_in_the_fab_the_scenario_plays_in()
    {
        var catalog = Catalog(total: 1, wanted: "camera-001", wantedAt: 0);

        await ReadBackAsync(catalog, "camera-001");

        catalog.Registrations.ShouldBe(["/cameras?fabId=munich"]);
    }

    [Fact]
    public async Task Every_read_back_request_carries_the_bearer_token()
    {
        var catalog = Catalog(total: 250, wanted: "camera-241", wantedAt: 240);

        await ReadBackAsync(catalog, "camera-241");

        catalog.Authorizations.Count.ShouldBe(2);
        catalog.Authorizations.ShouldAllBe(authorization => authorization == "Bearer stub-token");
    }

    private static StubHandler Catalog(int total, string wanted, int wantedAt, int? reportedCount = null)
    {
        return new StubHandler(query =>
        {
            var offset = ParseOffset(query);
            var take = Math.Max(0, Math.Min(PageSize, total - offset));

            var items = string.Join(",", Enumerable.Range(offset, take).Select(index =>
            {
                var name = index == wantedAt ? wanted : $"filler-{index}";
                return $$"""{"cameraIdentifier":"{{Guid.CreateVersion7()}}","name":"{{name}}"}""";
            }));

            return RespondJson($$"""{"items":[{{items}}],"count":{{reportedCount ?? total}},"offset":{{offset}},"limit":{{PageSize}}}""");
        });
    }

    private static int ParseOffset(string query)
    {
        var marker = query.IndexOf("offset=", StringComparison.Ordinal);

        return marker < 0 ? 0 : int.Parse(query[(marker + "offset=".Length)..].Split('&')[0], CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Drives the read-back through the public surface: a POST answered 409
    /// sends the client down the already-registered path.
    /// </summary>
    private static Task<Guid?> ReadBackAsync(StubHandler catalog, string name)
    {
        HttpClient tokens = new(new StubHandler(_ =>
            RespondJson("""{"access_token":"stub-token","expires_in":300,"token_type":"Bearer"}""")));

        KeycloakTokenProvider provider = new(
            new FakeHttpClientFactory(tokens),
            Options.Create(new SimulatorOptions
            {
                KeycloakUrl = "https://keycloak.test",
                Realm = "smart-sentinel-eye",
                ClientId = "scenario-simulator",
                ClientSecret = "stub-secret",
            }),
            TimeProvider.System,
            NullLogger<KeycloakTokenProvider>.Instance);

        HttpClient http = new(catalog) { BaseAddress = new Uri("https://cameras.test") };

        return new CameraCatalogClient(
                http,
                provider,
                Options.Create(new SimulatorOptions { RtspHost = "rtsp.test" }),
                NullLogger<CameraCatalogClient>.Instance)
            .RegisterCameraAsync(name, "cam/1", CancellationToken.None);
    }

    private static HttpResponseMessage RespondJson(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    /// <summary>
    /// Answers list requests from a rule and records the queries. A POST is
    /// always a conflict, which is what routes the client into the read-back.
    /// </summary>
    private sealed class StubHandler(Func<string, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<string> Queries { get; } = [];

        public List<string> Registrations { get; } = [];

        public List<string?> Authorizations { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Post && request.RequestUri!.AbsolutePath == "/cameras")
            {
                Registrations.Add(request.RequestUri.PathAndQuery);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Conflict));
            }

            var query = request.RequestUri!.PathAndQuery;

            if (query.StartsWith("/cameras", StringComparison.Ordinal))
            {
                Queries.Add(query);
                Authorizations.Add(request.Headers.Authorization?.ToString());
            }

            return Task.FromResult(respond(query));
        }
    }
}
