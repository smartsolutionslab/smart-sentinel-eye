using System.Globalization;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using SmartSentinelEye.Integration.Tests.Builders.Automation;
using SmartSentinelEye.Integration.Tests.Builders.LayoutComposition;
using SmartSentinelEye.Integration.Tests.Builders.SystemVariables;
using SmartSentinelEye.Integration.Tests.Fixtures;
using SmartSentinelEye.LayoutComposition.Infrastructure.Broadcasting;

namespace SmartSentinelEye.Integration.Tests.Automation;

/// <summary>
/// Measures the whole <c>event → overlay state</c> leg of constitution §IV: from EventIngestion accepting a
/// plant-floor event to the resolved text arriving at a subscribed hub client. One event at a time on a warm
/// stack, so it is single-event latency and says nothing about a loaded one. The browser is not part of it.
/// </summary>
[Collection(AspireCollection.Name)]
[Trait("Category", "Measurement")]
public sealed class EventToOverlayLatencyTests(AspireFixture aspire, ITestOutputHelper output)
{
    private const string Fab = "munich";
    private const int Warmups = 20;
    private const int Samples = 200;

    // Consecutive events must yield different values: an unchanged value pushes no frame.
    private const int CycleTimes = 30;

    private static readonly TimeSpan FirstFrameWindow = TimeSpan.FromSeconds(120);
    private static readonly TimeSpan FrameWindow = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task How_long_a_plant_event_takes_to_reach_a_wall()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var variable = $"leg{suffix}";
        var kind = $"PlcLeg{suffix}";
        await PublishAWallShowingAsync(variable);
        await ActivateRuleAsync($"leg{suffix}", variable, kind);

        await using var wall = await ConnectAsync();
        var frames = Channel.CreateUnbounded<(string Text, DateTimeOffset At)>();
        wall.On<JsonElement>(
            nameof(ILayoutLifecycleClient.ResolvedOverlayTextChanged),
            payload => frames.Writer.TryWrite((
                payload.GetProperty("texts").EnumerateArray().First().GetProperty("resolved").GetString() ?? string.Empty,
                DateTimeOffset.UtcNow)));
        await wall.StartAsync();

        PlantFloor plant = new(aspire);
        List<DateTimeOffset> arrivals = [];
        for (var index = 0; index < Warmups + Samples; index++)
        {
            await plant.PublishAsync(kind, CycleTime(index));
            var frame = await frames.Reader.ReadAsync()
                .AsTask()
                .WaitAsync(index == 0 ? FirstFrameWindow : FrameWindow);
            frame.Text.ShouldBe($"Leg: {ExpectedValue(index)}", $"event {index} must be answered by its own frame");
            arrivals.Add(frame.At);
        }

        var accepted = await AcceptedAsync(variable, arrivals.Count);
        accepted.Length.ShouldBe(arrivals.Count, "every event must have left one row in the audit log");

        double[] milliseconds = [.. arrivals.Zip(accepted, (arrived, moment) => (arrived - moment).TotalMilliseconds)];
        double[] warm = [.. milliseconds.Skip(Warmups).Order()];
        warm[0].ShouldBeGreaterThan(0, "a frame cannot arrive before its event was accepted");

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"[event -> overlay state] first event {milliseconds[0]:F0} ms; then n={warm.Length}: "
            + $"p50={Percentile(warm, 0.50):F1} p95={Percentile(warm, 0.95):F1} p99={Percentile(warm, 0.99):F1} "
            + $"max={warm[^1]:F1} ms (event accepted -> frame at the hub client; budget 200 ms)"));
    }

    private static int CycleTime(int index) => (index % CycleTimes) + 1;

    private static string ExpectedValue(int index) =>
        (100 - (CycleTime(index) * 2)).ToString(CultureInfo.InvariantCulture);

    private static double Percentile(double[] sorted, double fraction) =>
        sorted[(int)Math.Round(fraction * (sorted.Length - 1))];

    private async Task<HubConnection> ConnectAsync()
    {
        var token = await aspire.GetAdminAccessTokenAsync();

        return new HubConnectionBuilder()
            .WithUrl(
                aspire.HubUri("layout-composition", LayoutLifecycleHub.Path),
                options => options.AccessTokenProvider = () => Task.FromResult<string?>(token))
            .Build();
    }

    // Audit writes are batched, so the last rows arrive a moment after the last frame.
    private async Task<DateTimeOffset[]> AcceptedAsync(string variable, int expected)
    {
        await using var audit = await aspire.CreateAuditObservabilityDbContextAsync(CancellationToken.None);
        DateTimeOffset[] moments = [];
        for (var attempt = 0; attempt < 60 && moments.Length < expected; attempt++)
        {
            await Task.Delay(TimeSpan.FromSeconds(1));
            moments = await audit.Database
                .SqlQueryRaw<DateTimeOffset>(
                    """
                    SELECT (payload->'Metadata'->>'RootIngestedAt')::timestamptz AS "Value"
                    FROM audit_events
                    WHERE event_kind = 'SystemVariableValueRequestedV1' AND payload->>'Name' = {0}
                    ORDER BY 1
                    """,
                    variable)
                .ToArrayAsync();
        }

        return moments;
    }

    private async Task PublishAWallShowingAsync(string variable)
    {
        using var variables = await aspire.CreateAdminClientAsync("system-variables");
        (await variables.PostAsJsonAsync("/system-variables", new DefineVariableBodyBuilder()
            .WithName(variable)
            .WithType("Number")
            .WithInitialValue("0")
            .WithTruthyLabel((string?)null)
            .WithFalsyLabel((string?)null)
            .Build())).EnsureSuccessStatusCode();

        using var overlays = await aspire.CreateAdminClientAsync("overlay-designer");
        var overlay = await OverlayRequests.PublishWithLabelAsync(overlays, $"Leg: {{{{{variable}}}}}", "Leg");

        using var layouts = await aspire.CreateAdminClientAsync("layout-composition");
        var created = await layouts.PostAsJsonAsync("/layouts", new CreateLayoutBodyBuilder()
            .WithName($"Leg-{Guid.NewGuid():N}"[..16])
            .WithGrid(1, 1)
            .WithTiles(new LayoutTileBodyBuilder()
                .WithCamera(await LayoutRequests.RegisterCameraAsync(aspire, Fab))
                .WithOverlay(overlay)
                .At(0, 0)
                .Build())
            .Build());
        created.EnsureSuccessStatusCode();
        var layout = await created.Content.ReadFromJsonAsync<Guid>();
        (await LayoutRequests.PostAsync(layouts, layout, "revisions/1/publish")).EnsureSuccessStatusCode();

        await OverlaySnapshotReadiness.WaitUntilResolvableAsync(variables, overlay, variable);
    }

    private async Task ActivateRuleAsync(string name, string variable, string kind)
    {
        using var rules = await aspire.CreateAdminClientAsync("automation");
        (await rules.PostAsJsonAsync($"/rules?fabId={Fab}", new CreateRuleBodyBuilder()
            .WithName(name)
            .WithTriggerSource("plc")
            .WithTriggerKind(kind)
            .WithPredicate("$.payload.cycleTime <= 30")
            .WithActionType("SetVariableValue")
            .WithVariableName(variable)
            .WithValueExpression("100 - $.payload.cycleTime * 2")
            .WithOverlayIdentifier((Guid?)null)
            .WithDurationMs((int?)null)
            .Build())).EnsureSuccessStatusCode();
        (await RuleRequests.PostAsync(rules, name, "publish")).EnsureSuccessStatusCode();
    }
}
