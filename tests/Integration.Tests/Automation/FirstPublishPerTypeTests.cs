using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;
using SmartSentinelEye.Integration.Tests.Builders.Automation;
using SmartSentinelEye.Integration.Tests.Builders.SystemVariables;
using SmartSentinelEye.Integration.Tests.Fixtures;
using SmartSentinelEye.LayoutComposition.Infrastructure.Broadcasting;
using Xunit.Abstractions;

namespace SmartSentinelEye.Integration.Tests.Automation;

/// <summary>
/// Spec 023 T013. Tests the one hypothesis that predicts the observed shape —
/// that the cost is paid once per <b>message type</b> on its first publish, not
/// once per process — by arranging which type goes first rather than by reading
/// spans.
///
/// <para>
/// <b>The design is a discriminator, not a demonstration.</b> Four events in one
/// run, each with its own trigger kind so exactly one rule fires:
/// </para>
///
/// <list type="table">
///   <item><term>A — highlight</term><description>first <c>FabEventIngestedV1</c> and first <c>OverlayHighlightRequestedV1</c></description></item>
///   <item><term>B — variable</term><description>first <c>SystemVariableValueRequestedV1</c>; everything else already warm</description></item>
///   <item><term>C — variable</term><description>nothing new</description></item>
///   <item><term>D — highlight</term><description>nothing new</description></item>
/// </list>
///
/// <para>
/// <b>B decides it.</b> If the cost is per message type, B is slow even though a
/// full event has already completed before it. If the cost is simply "the first
/// event pays for everything", B is fast and the hypothesis is dead. C and D
/// bound the answer from the other side: whatever B costs, its repeat must be
/// cheap, or the effect is not about firstness at all.
/// </para>
///
/// <para>
/// No production change and no startup warming: warming the path before knowing
/// what it costs is exactly what spec 023 exists to avoid.
/// </para>
/// </summary>
[Collection(AspireCollection.Name)]
[Trait("Category", "Measurement")]
public class FirstPublishPerTypeTests(AspireFixture aspire, ITestOutputHelper output)
{
    private const string Fab = "munich";
    private const int HighlightMs = 2_500;

    private readonly PlantFloor plant = new(aspire);

    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(60);

    [Fact]
    public async Task Whether_the_cost_is_paid_once_per_message_type()
    {
        using var variables = await aspire.CreateAdminClientAsync("system-variables");
        using var rules = await aspire.CreateAdminClientAsync("automation");

        // Connected once, before anything is published, so hub setup is not
        // charged to whichever highlight round happens to be first.
        ConcurrentFrames frames = new();
        await using var kiosk = await ListenAsync(frames);

        // Which queues exist before anything is published decides whether the
        // per-type cost can be broker provisioning at all: a queue that already
        // exists cannot be created by the publish that follows it.
        output.WriteLine("queues before any publish: " + await QueueNamesAsync());
        output.WriteLine("");
        output.WriteLine("round | kind      | new message type(s)                    | arrival -> effect");

        await HighlightRoundAsync(rules, kiosk: frames, "A", "FabEventIngestedV1 + OverlayHighlightRequestedV1");
        await VariableRoundAsync(variables, rules, "B", "SystemVariableValueRequestedV1");
        await VariableRoundAsync(variables, rules, "C", "none");
        await HighlightRoundAsync(rules, kiosk: frames, "D", "none");

        output.WriteLine("");
        output.WriteLine("If B is slow, the cost is per message type. If B is fast, it is not.");
    }

    private async Task VariableRoundAsync(
        HttpClient variables, HttpClient rules, string round, string newTypes)
    {
        var variable = $"perty{Guid.NewGuid():N}"[..16];
        var kind = $"PlcKind{round}";
        await DefineVariableAsync(variables, variable);
        await ActivateVariableRuleAsync(rules, variable, kind);

        var t0 = DateTimeOffset.UtcNow;
        await plant.PublishAsync(kind, cycleTime: 10);

        var applied = await WaitForAsync(async () =>
        {
            var fetched = await variables.GetAsync($"/system-variables/{variable}");
            if (!fetched.IsSuccessStatusCode)
            {
                return false;
            }

            var body = await fetched.Content.ReadFromJsonAsync<JsonElement>();
            return body.TryGetProperty("value", out var value) && value.GetString() == "80";
        }, t0);

        Report(round, kind, newTypes, applied);
    }

    private async Task HighlightRoundAsync(
        HttpClient rules, ConcurrentFrames kiosk, string round, string newTypes)
    {
        var overlay = Guid.NewGuid();
        var kind = $"PlcKind{round}";
        await ActivateHighlightRuleAsync(rules, overlay, kind);

        var t0 = DateTimeOffset.UtcNow;
        await plant.PublishAsync(kind, cycleTime: 10);

        var seen = await WaitForAsync(() => Task.FromResult(kiosk.Contains(overlay)), t0);

        Report(round, kind, newTypes, seen);
    }

    /// <summary>
    /// Asks the broker which queues exist, through the management plugin. The
    /// discriminator this run turns on: broker provisioning and code generation
    /// both cost time once per type, but only one of them can be ruled out by a
    /// queue that already exists before the publish that would have created it.
    /// </summary>
    private async Task<string> QueueNamesAsync()
    {
        var management = aspire.App.GetEndpoint("rabbitmq", "management");

        // Credentials off the connection string rather than guessed: the broker
        // user is whatever the AppHost parameterised, and a 401 here would look
        // exactly like "no queues" while meaning "no answer".
        var connection = await aspire.App.GetConnectionStringAsync("rabbitmq") ?? "";
        var userInfo = new Uri(connection).UserInfo;

        using HttpClient client = new() { BaseAddress = management };
        client.DefaultRequestHeaders.Authorization = new("Basic",
            Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(Uri.UnescapeDataString(userInfo))));

        var response = await client.GetAsync("/api/queues");
        if (!response.IsSuccessStatusCode)
        {
            return "(management API said " + (int)response.StatusCode + ")";
        }

        var queues = await response.Content.ReadFromJsonAsync<JsonElement>();
        List<string> names = [];
        foreach (var queue in queues.EnumerateArray())
        {
            var name = queue.GetProperty("name").GetString() ?? "";
            if (name.Contains("V1", StringComparison.Ordinal))
            {
                names.Add(name[(name.LastIndexOf('.') + 1)..]);
            }
        }

        return names.Count == 0 ? "(none carrying a message type)" : string.Join(", ", names.Order());
    }

    private void Report(string round, string kind, string newTypes, TimeSpan? elapsed) =>
        output.WriteLine(
            $"  {round}   | {kind,-9} | {newTypes,-38} | "
            + (elapsed is null ? "never" : $"{elapsed.Value.TotalMilliseconds,8:F0} ms"));

    private static async Task<TimeSpan?> WaitForAsync(Func<Task<bool>> observed, DateTimeOffset from)
    {
        var deadline = from + Deadline;
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (await observed())
            {
                return DateTimeOffset.UtcNow - from;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(25));
        }

        return null;
    }

    private async Task<HubConnection> ListenAsync(ConcurrentFrames frames)
    {
        var token = await aspire.GetAdminAccessTokenAsync();

        var kiosk = new HubConnectionBuilder()
            .WithUrl(
                aspire.HubUri("layout-composition", LayoutLifecycleHub.Path),
                options => options.AccessTokenProvider = () => Task.FromResult<string?>(token))
            .Build();

        kiosk.On<JsonElement>(
            nameof(ILayoutLifecycleClient.OverlayHighlightChanged),
            frame => frames.Add(frame.GetProperty("overlay").GetGuid()));

        await kiosk.StartAsync();
        return kiosk;
    }

    private sealed class ConcurrentFrames
    {
        private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, byte> seen = new();

        public void Add(Guid overlay) => seen.TryAdd(overlay, 0);

        public bool Contains(Guid overlay) => seen.ContainsKey(overlay);
    }

    private static async Task DefineVariableAsync(HttpClient variables, string name)
    {
        var definition = new DefineVariableBodyBuilder()
            .WithName(name)
            .WithType("Number")
            .WithInitialValue("0")
            .WithTruthyLabel((string?)null)
            .WithFalsyLabel((string?)null)
            .Build();
        var defined = await variables.PostAsJsonAsync("/system-variables", definition);

        defined.EnsureSuccessStatusCode();
    }

    private static Task ActivateVariableRuleAsync(HttpClient rules, string variable, string kind)
    {
        var definition = new CreateRuleBodyBuilder()
            .WithName($"pv{Guid.NewGuid():N}"[..18])
            .WithTriggerSource("plc")
            .WithTriggerKind(kind)
            .WithPredicate("$.payload.cycleTime <= 30")
            .WithActionType("SetVariableValue")
            .WithVariableName(variable)
            .WithValueExpression("100 - $.payload.cycleTime * 2")
            .WithOverlayIdentifier((Guid?)null)
            .WithDurationMs((int?)null)
            .Build();

        return ActivateAsync(rules, definition);
    }

    private static Task ActivateHighlightRuleAsync(HttpClient rules, Guid overlay, string kind)
    {
        var definition = new CreateRuleBodyBuilder()
            .WithName($"ph{Guid.NewGuid():N}"[..18])
            .WithTriggerSource("plc")
            .WithTriggerKind(kind)
            .WithPredicate("$.payload.cycleTime <= 30")
            .WithActionType("HighlightOverlay")
            .WithVariableName((string?)null)
            .WithValueExpression((string?)null)
            .WithOverlayIdentifier((Guid?)overlay)
            .WithDurationMs((int?)HighlightMs)
            .Build();

        return ActivateAsync(rules, definition);
    }

    private static async Task ActivateAsync(HttpClient rules, CreateRuleBody definition)
    {
        var name = definition.Name;

        var created = await rules.PostAsJsonAsync($"/rules?fabId={Fab}", definition);
        created.EnsureSuccessStatusCode();

        var fetched = await rules.GetAsync($"/rules/{name}?fabId={Fab}");
        fetched.EnsureSuccessStatusCode();
        var version = (await fetched.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("version").GetInt32();

        using HttpRequestMessage publish = new(HttpMethod.Post, $"/rules/{name}/publish?fabId={Fab}");
        publish.Headers.TryAddWithoutValidation("If-Match", $"\"{version}\"");
        (await rules.SendAsync(publish)).EnsureSuccessStatusCode();
    }
}
