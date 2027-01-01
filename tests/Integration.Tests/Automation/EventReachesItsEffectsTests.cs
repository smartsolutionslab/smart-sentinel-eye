using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;
using SmartSentinelEye.Integration.Tests.Builders.Automation;
using SmartSentinelEye.Integration.Tests.Builders.SystemVariables;
using SmartSentinelEye.Integration.Tests.Fixtures;
using SmartSentinelEye.Integration.Tests.Messaging;
using SmartSentinelEye.LayoutComposition.Infrastructure.Broadcasting;
using SmartSentinelEye.Shared.Contracts;
using SmartSentinelEye.Shared.Contracts.EventIngestion;

namespace SmartSentinelEye.Integration.Tests.Automation;

/// <summary>
/// Spec 022. The product's purpose is that something happening on the plant
/// floor changes what an operator sees. Until this test, nothing verified that
/// it does.
///
/// <para>
/// Every part of the journey was tested and passing — receiving the event,
/// deciding what it means, setting the value, showing it. What was never tested
/// is the journey itself, and the parts are joined by messages crossing four
/// services. That gap was open, spec 021 broke exactly there, and <b>228
/// integration tests, twenty coverage gates and a green build all passed</b>. A
/// person reading the code found it.
/// </para>
///
/// <para>
/// <b>What this asserts, and what it must never assert.</b> Each of these was
/// true throughout the failure and would have passed against it:
/// <c>FabEventIngestedV1</c> was published; the rule was evaluated; the effects
/// were computed; <c>SystemVariableValueRequestedV1</c> was published — that one
/// <i>is</i> what broke, into a message context nobody flushed; the event was
/// stored and readable, which is what made the break invisible.
/// </para>
///
/// <para>
/// So the assertions are the two <b>effects</b> — the changed value, read back
/// the way an operator's overlay resolves it, and the highlight frame, taken at
/// the hub a kiosk connects to. They are the only state downstream of every
/// join, and they travel to different contexts by different routes, so covering
/// one proves nothing about the other.
/// </para>
/// </summary>
[Collection(AspireCollection.Name)]
public class EventReachesItsEffectsTests(AspireFixture aspire, ITestOutputHelper output)
{
    private const string Fab = "munich";

    /// <summary>How long a highlight stays lit — asserted, so the frame is this rule's.</summary>
    private const int HighlightMs = 2_500;

    private readonly PlantFloor plant = new(aspire);

    /// <summary>
    /// Four services and a broker. Generous, and bounded — FR-009 wants "late"
    /// and "never" told apart, which a fixed sleep cannot do.
    /// </summary>
    private static readonly TimeSpan EffectDeadline = TimeSpan.FromSeconds(60);

    /// <summary>
    /// FR-001, SC-001. The whole feature in one case.
    /// </summary>
    [Fact]
    public async Task An_event_from_the_plant_floor_changes_the_variable_a_rule_names()
    {
        using var variables = await aspire.CreateAdminClientAsync("system-variables");
        using var rules = await aspire.CreateAdminClientAsync("automation");

        var variable = $"oee{Guid.NewGuid():N}"[..16];
        await DefineVariableAsync(variables, variable, "0");
        output.WriteLine($"defined {variable} = 0");

        // Defined first on purpose: SetVariableValueCommandHandler refuses a
        // variable it cannot find, so without this the rule would fire, the
        // request would be published, and the effect would be refused three
        // contexts away — a failure that looks like a broken journey and is not.
        var rule = await ActivateRuleAsync(rules, variable);
        output.WriteLine($"activated rule {rule}");

        await plant.PublishAsync("PlcCycleStart", cycleTime: 10);
        output.WriteLine("published a matching event over the broker");

        var observed = await WaitForValueAsync(variables, variable, expected: "80");

        observed.ShouldBe(
            "80",
            $"the event never reached the variable. Last read: {observed ?? "<absent>"}. "
            + "The rule was active and the event was published, so the break is in one of "
            + "the joins between EventIngestion, Automation and SystemVariables — which is "
            + "exactly the failure this test exists to catch.");
    }

    /// <summary>
    /// FR-002, SC-001 — the other effect. It leaves Automation on a different
    /// message, lands in a different context, and arrives over SignalR rather
    /// than a read API, so the value case proves nothing about it.
    ///
    /// <para>
    /// Taken at the hub because that is where the product's own boundary is: the
    /// kiosk applying a CSS class is the browser's job and the e2e suite's. The
    /// overlay identifier need not exist — a highlight is addressed to a fab
    /// group, not resolved against a layout — so the frame is matched on the
    /// identifier and the duration the rule named, which is what distinguishes
    /// it from any other highlight the fixture happens to be carrying.
    /// </para>
    ///
    /// <para>
    /// <b>Spec 067 T003 (#2069) adds one assertion here rather than a fixture
    /// of its own:</b> that the frame names the fab whose rule produced it.
    /// Without it, the highlight's new field would be asserted only by a
    /// TypeScript interface, which proves nothing about what the server sends —
    /// and this is the only place in the suite where a real rule fires and a
    /// real highlight frame is read off a real hub.
    /// </para>
    /// </summary>
    [Fact]
    public async Task An_event_from_the_plant_floor_highlights_the_overlay_a_rule_names()
    {
        using var rules = await aspire.CreateAdminClientAsync("automation");

        var overlay = Guid.CreateVersion7();
        var rule = await ActivateHighlightRuleAsync(rules, overlay);
        output.WriteLine($"activated highlight rule {rule} for overlay {overlay}");

        TaskCompletionSource<HighlightFrame> highlighted = new();
        await using var kiosk = await ListenForHighlightAsync(overlay, highlighted);

        // Connected before the event, not after: the frame is pushed once and
        // not replayed, so a listener that joins late hears nothing and reports
        // a working journey as broken.
        await plant.PublishAsync("PlcCycleStart", cycleTime: 10);
        output.WriteLine("published a matching event over the broker");

        var started = DateTimeOffset.UtcNow;
        using CancellationTokenSource budget = new(EffectDeadline);

        HighlightFrame frame = new(null, 0);
        var arrived = true;
        try
        {
            frame = await highlighted.Task.WaitAsync(budget.Token);
        }
        catch (OperationCanceledException)
        {
            arrived = false;
        }

        arrived.ShouldBeTrue(
            "the highlight never reached the hub. The rule was active and the event was "
            + "published, so the break is in one of the joins between EventIngestion, "
            + "Automation and LayoutComposition — which is exactly the failure this test "
            + "exists to catch.");

        output.WriteLine(
            $"overlay {overlay} highlighted after {(DateTimeOffset.UtcNow - started).TotalMilliseconds:F0} ms");

        frame.DurationMs.ShouldBe(
            HighlightMs, "the frame arrived carrying a duration no rule in this test asked for");

        // Spec 067 T003 (#2069). The rule fired in munich and the frame was
        // addressed to munich's group — and then said so nowhere. A screen
        // holding two fabs joins two groups, so without this field it cannot
        // tell this highlight from the other plant's, and lights a tile for an
        // event that happened 500 km away.
        frame.NamedFab.ShouldBe(
            Fab,
            "the highlight frame does not name the fab whose rule produced it, so a screen "
            + "holding more than one fab cannot refuse another plant's highlight (#2069)");
    }

    /// <summary>
    /// FR-003, SC-003. Without this, a positive assertion that cannot fail is
    /// indistinguishable from a passing one — a test asserting a value equals
    /// what it already was would pass on a completely dead system.
    ///
    /// <para>
    /// <b>Two rules and one event, rather than a rule and a wait.</b> The
    /// obvious shape — publish something nothing matches, sleep, assert nothing
    /// changed — cannot fail for the right reason. It reports "unchanged" on a
    /// dead broker, an unpersisted event, or simply a stack slower than the
    /// sleep, and this suite measures the first event of a run at 12–14 s. The
    /// matching rule removes all three: both effects are fanned out from the
    /// same event in the same pass, so once the matched variable has moved, the
    /// ignored one has had its chance and did not take it.
    /// </para>
    /// </summary>
    [Fact]
    public async Task An_event_changes_only_the_variable_whose_rule_matches_it()
    {
        using var variables = await aspire.CreateAdminClientAsync("system-variables");
        using var rules = await aspire.CreateAdminClientAsync("automation");

        var matched = $"hit{Guid.NewGuid():N}"[..16];
        var ignored = $"idle{Guid.NewGuid():N}"[..16];
        await DefineVariableAsync(variables, matched, "0");
        await DefineVariableAsync(variables, ignored, "7");

        await ActivateRuleAsync(rules, matched);
        await ActivateRuleAsync(rules, ignored, triggerKind: "PlcSomethingElse");

        await plant.PublishAsync("PlcCycleStart", cycleTime: 10);
        output.WriteLine("published one event that matches one of the two active rules");

        // The sync point, and the proof the system is alive at all.
        (await WaitForValueAsync(variables, matched, expected: "80")).ShouldBe(
            "80", "the matching rule's effect never arrived, so this case establishes nothing");

        var observed = await ReadValueAsync(variables, ignored);
        output.WriteLine($"{ignored} after an event its rule does not match: {observed}");

        observed.ShouldBe("7", "an event no rule matches changed a variable anyway");
    }

    /// <summary>
    /// FR-004's edge case. Redelivery stopped being rare with spec 020 — the
    /// broker now redelivers anything unacknowledged — so the same event
    /// arriving twice is an ordinary case rather than an exotic one.
    ///
    /// <para>
    /// <b>What this does and does not establish.</b> The duplicate is stopped at
    /// the first join: <c>IngestEventCommandHandler</c> checks
    /// <c>ExistsAsync(fab, identifier)</c> and returns <c>EventAlreadyIngested</c>
    /// <i>before</i> raising <c>FabEventIngestedV1</c>, so it never reaches
    /// Automation or SystemVariables. This therefore covers ingestion
    /// idempotency end to end, and says nothing about SystemVariables' own
    /// dedup-by-causing-event, which would need a duplicate that gets past
    /// ingestion to exercise. Said here because a test whose name promises more
    /// than it checks is the failure mode this whole feature exists to fix.
    /// </para>
    /// </summary>
    [Fact]
    public async Task A_redelivered_event_applies_its_effect_once()
    {
        using var variables = await aspire.CreateAdminClientAsync("system-variables");
        using var rules = await aspire.CreateAdminClientAsync("automation");

        var variable = $"dup{Guid.NewGuid():N}"[..16];
        await DefineVariableAsync(variables, variable, "0");
        await ActivateRuleAsync(rules, variable);

        var payload = PlantFloor.Payload("PlcCycleStart", cycleTime: 10);
        await plant.PublishRawAsync(payload);
        await plant.PublishRawAsync(payload);
        output.WriteLine("published the identical event twice");

        var observed = await WaitForValueAsync(variables, variable, expected: "80");
        observed.ShouldBe("80", "the effect did not arrive at all");

        // The value is idempotent, so this asserts the weaker but honest thing:
        // a duplicate did not corrupt it. A counter would prove more, and rules
        // do not currently have an action that increments.
        await Task.Delay(TimeSpan.FromSeconds(5));
        (await ReadValueAsync(variables, variable)).ShouldBe(
            "80", "a redelivered event changed the value a second time");
    }

    /// <summary>
    /// Automation keeps no record of the events it has handled, so the variable's own context has to
    /// recognise the repeat. A second event closes the case: once its value stands, the repeat has had its turn.
    /// </summary>
    [Fact]
    public async Task An_event_delivered_twice_to_the_rules_sets_the_variable_once_and_leaves_no_row_behind()
    {
        var cancellationToken = CancellationToken.None;
        using var variables = await aspire.CreateAdminClientAsync("system-variables");
        using var rules = await aspire.CreateAdminClientAsync("automation");

        var variable = $"twice{Guid.NewGuid():N}"[..16];
        await DefineVariableAsync(variables, variable, "0");
        await ActivateRuleAsync(rules, variable);
        var initialVersion = await VariableRequests.VersionAsync(variables, variable);

        var repeated = Guid.CreateVersion7();
        await RuleEventRedeliveryProbe.DeliverAsync(aspire, repeated, CycleStart(cycleTime: 10), times: 2, cancellationToken);
        await RuleEventRedeliveryProbe.DeliverAsync(
            aspire, Guid.CreateVersion7(), CycleStart(cycleTime: 20), times: 1, cancellationToken);

        (await WaitForValueAsync(variables, variable, expected: "60")).ShouldBe("60", "the closing event never arrived");
        (await VariableRequests.VersionAsync(variables, variable) - initialVersion).ShouldBe(
            2, "the repeated event must count once, the closing one once");
        (await RuleEventRedeliveryProbe.InboxRowsAsync(aspire, repeated, cancellationToken)).ShouldBe(0);
    }

    /// <summary>
    /// Two Active rules write one variable from one event. Both requests share the
    /// fab and the causing event, so a dedup keyed on those alone applies the first
    /// and drops the second, leaving the earlier-declared rule's value standing.
    /// </summary>
    [Fact]
    public async Task Two_rules_setting_one_variable_from_one_event_both_apply_and_the_later_declared_rule_wins()
    {
        using var variables = await aspire.CreateAdminClientAsync("system-variables");
        using var rules = await aspire.CreateAdminClientAsync("automation");

        var variable = $"two{Guid.NewGuid():N}"[..16];
        await DefineVariableAsync(variables, variable, "0");
        var initialVersion = await VariableRequests.VersionAsync(variables, variable);

        await ActivateRuleAsync(rules, variable, valueExpression: "50");
        await ActivateRuleAsync(rules, variable, valueExpression: "75");

        await plant.PublishAsync("PlcCycleStart", cycleTime: 10);
        output.WriteLine("published one event that matches both rules");

        var (version, value) = await WaitForVersionAndValueAsync(
            variables, variable, initialVersion + 2, expected: "75");

        (version - initialVersion).ShouldBeGreaterThanOrEqualTo(
            2,
            $"only one rule's request was applied. Last observed: version {version}, value {value ?? "<absent>"}");
        value.ShouldBe(
            "75",
            $"the later-declared rule's value did not stay. Last observed: version {version}, value {value ?? "<absent>"}");
    }

    // ---- arranging -----------------------------------------------------------

    private static FabEventIngestedV1 CycleStart(int cycleTime)
    {
        var eventIdentifier = Guid.CreateVersion7();
        var now = DateTimeOffset.UtcNow;

        return new FabEventIngestedV1(
            eventIdentifier,
            Fab,
            "plc",
            "station-4",
            "PlcCycleStart",
            now,
            now,
            $$"""{"cycleTime":{{cycleTime}}}""",
            new EventMetadata(Guid.CreateVersion7(), now, Fab, null, now));
    }

    private static async Task DefineVariableAsync(HttpClient variables, string name, string initial)
    {
        var body = new DefineVariableBodyBuilder()
            .WithName(name)
            .WithType("Number")
            .WithInitialValue(initial)
            .WithTruthyLabel((string?)null)
            .WithFalsyLabel((string?)null)
            .Build();
        var defined = await VariableRequests.DefineAsync(variables, body, "/system-variables", CancellationToken.None);

        defined.EnsureSuccessStatusCode();
    }

    /// <summary>
    /// Creates a rule and <b>publishes</b> it, then asserts it reads back Active
    /// (FR-006).
    ///
    /// <para>
    /// <c>POST /rules</c> mints a Draft, and only Active rules are evaluated —
    /// <c>RuleEvaluator</c> reads a cache that <c>PublishRuleCommandHandler</c>
    /// upserts. A test that created a rule and stopped would seed something that
    /// cannot fire, observe no effect, and pass or fail for a reason that has
    /// nothing to do with the journey. Asserting the state here is what makes a
    /// downstream failure attributable.
    /// </para>
    /// </summary>
    private static Task<string> ActivateRuleAsync(
        HttpClient rules,
        string variable,
        string triggerKind = "PlcCycleStart",
        string valueExpression = "100 - $.payload.cycleTime * 2")
    {
        var name = $"reach{Guid.NewGuid():N}"[..18];

        var definition = new CreateRuleBodyBuilder()
            .WithName(name)
            .WithTriggerSource("plc")
            .WithTriggerKind(triggerKind)
            .WithPredicate("$.payload.cycleTime <= 30")
            .WithActionType("SetVariableValue")
            .WithVariableName(variable)
            .WithValueExpression(valueExpression)
            .WithOverlayIdentifier((Guid?)null)
            .WithDurationMs((int?)null)
            .Build();

        return ActivateAsync(rules, name, definition);
    }

    /// <summary>
    /// The same lifecycle, the other action. A highlight names an overlay and a
    /// duration instead of a variable and an expression, and leaves by a
    /// different route to a different context.
    /// </summary>
    private static Task<string> ActivateHighlightRuleAsync(HttpClient rules, Guid overlay)
    {
        var name = $"light{Guid.NewGuid():N}"[..18];

        var definition = new CreateRuleBodyBuilder()
            .WithName(name)
            .WithTriggerSource("plc")
            .WithTriggerKind("PlcCycleStart")
            .WithPredicate("$.payload.cycleTime <= 30")
            .WithActionType("HighlightOverlay")
            .WithVariableName((string?)null)
            .WithValueExpression((string?)null)
            .WithOverlayIdentifier((Guid?)overlay)
            .WithDurationMs((int?)HighlightMs)
            .Build();

        return ActivateAsync(rules, name, definition);
    }

    private static async Task<string> ActivateAsync(HttpClient rules, string name, object definition)
    {
        var created = await rules.PostAsJsonAsync($"/rules?fabId={Fab}", definition);
        created.StatusCode.ShouldBe(
            System.Net.HttpStatusCode.Created, await created.Content.ReadAsStringAsync());

        var version = await VersionOfAsync(rules, name);

        using HttpRequestMessage publish = new(HttpMethod.Post, $"/rules/{name}/publish?fabId={Fab}");
        publish.Headers.TryAddWithoutValidation("If-Match", $"\"{version}\"");
        var published = await rules.SendAsync(publish);
        published.EnsureSuccessStatusCode();

        var readBack = await rules.GetAsync($"/rules/{name}?fabId={Fab}");
        readBack.EnsureSuccessStatusCode();
        var body = await readBack.Content.ReadFromJsonAsync<JsonElement>();

        body.GetProperty("state").GetString().ShouldBe(
            "Active",
            "the rule is not Active, so nothing it says would have happened regardless "
            + "of whether the journey works — a test relying on it would pass or fail "
            + "for the wrong reason");

        return name;
    }

    private static async Task<int> VersionOfAsync(HttpClient rules, string name)
    {
        var fetched = await rules.GetAsync($"/rules/{name}?fabId={Fab}");
        fetched.EnsureSuccessStatusCode();
        var body = await fetched.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("version").GetInt32();
    }

    // ---- observing -----------------------------------------------------------

    /// <summary>
    /// Polls to a deadline and reports what it last saw, so a failure says
    /// whether the effect was late or absent (FR-009). A fixed sleep would be
    /// slower and would answer neither question.
    /// </summary>
    private async Task<string?> WaitForValueAsync(HttpClient variables, string name, string expected)
    {
        var deadline = DateTimeOffset.UtcNow + EffectDeadline;
        var started = DateTimeOffset.UtcNow;
        string? observed = null;

        while (DateTimeOffset.UtcNow < deadline)
        {
            observed = await ReadValueAsync(variables, name);
            if (observed == expected)
            {
                output.WriteLine(
                    $"{name} = {observed} after {(DateTimeOffset.UtcNow - started).TotalMilliseconds:F0} ms");
                return observed;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(250));
        }

        output.WriteLine($"{name} never reached {expected}; last seen {observed ?? "<absent>"}");
        return observed;
    }

    private async Task<(int Version, string? Value)> WaitForVersionAndValueAsync(
        HttpClient variables, string name, int minimumVersion, string expected)
    {
        var deadline = DateTimeOffset.UtcNow + EffectDeadline;
        var version = 0;
        string? value = null;

        while (DateTimeOffset.UtcNow < deadline)
        {
            var fetched = await variables.GetAsync($"/system-variables/{name}");
            if (fetched.IsSuccessStatusCode)
            {
                var body = await fetched.Content.ReadFromJsonAsync<JsonElement>();
                version = body.GetProperty("version").GetInt32();
                value = body.TryGetProperty("value", out var current) ? current.GetString() : null;
                if (version >= minimumVersion && value == expected)
                {
                    break;
                }
            }

            await Task.Delay(TimeSpan.FromMilliseconds(250));
        }

        output.WriteLine($"{name} at version {version} = {value ?? "<absent>"}");
        return (version, value);
    }

    /// <summary>
    /// Connects to the hub a kiosk connects to, as an operator holding the fab.
    /// The hub joins each of the caller's fabs to a group on connect, and the
    /// highlight is addressed to the rule's fab — so a token without it would
    /// see nothing and read exactly like a broken journey.
    /// </summary>
    private async Task<HubConnection> ListenForHighlightAsync(
        Guid overlay, TaskCompletionSource<HighlightFrame> highlighted)
    {
        var token = await aspire.GetAdminAccessTokenAsync();

        var kiosk = new HubConnectionBuilder()
            .WithUrl(
                aspire.HubUri("layout-composition", LayoutLifecycleHub.Path),
                options => options.AccessTokenProvider = () => Task.FromResult<string?>(token))
            .Build();

        kiosk.On<JsonElement>(
            nameof(ILayoutLifecycleClient.OverlayHighlightChanged),
            frame =>
            {
                if (frame.GetProperty("overlay").GetGuid() == overlay)
                {
                    highlighted.TrySetResult(new HighlightFrame(
                        frame.TryGetProperty("fab", out var fab) ? fab.GetString() : null,
                        frame.GetProperty("durationMs").GetInt32()));
                }
            });

        await kiosk.StartAsync();
        return kiosk;
    }

    /// <summary>
    /// What a kiosk reads off an <c>OverlayHighlightChanged</c> frame.
    ///
    /// <para>
    /// A record rather than a second listener, because the arrangement above is
    /// already a real rule firing over a real broker and duplicating it to read
    /// one more field would double this file's slowest test. <c>NamedFab</c> is
    /// nullable and read with <c>TryGetProperty</c> deliberately: the property
    /// does not exist today (#2069), and a hard <c>GetProperty</c> would throw
    /// inside the listener, leaving the completion source unset and reporting a
    /// missing field as a journey that never finished.
    /// </para>
    /// </summary>
    private sealed record HighlightFrame(string? NamedFab, int DurationMs);

    private static async Task<string?> ReadValueAsync(HttpClient variables, string name)
    {
        var fetched = await variables.GetAsync($"/system-variables/{name}");
        if (!fetched.IsSuccessStatusCode)
        {
            return null;
        }

        var body = await fetched.Content.ReadFromJsonAsync<JsonElement>();
        return body.TryGetProperty("value", out var value) ? value.GetString() : null;
    }

}
