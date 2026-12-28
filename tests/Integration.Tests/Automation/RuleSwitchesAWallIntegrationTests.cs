using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using SmartSentinelEye.Integration.Tests.Builders.Automation;
using SmartSentinelEye.Integration.Tests.Builders.EventIngestion;
using SmartSentinelEye.Integration.Tests.Builders.LayoutComposition;
using SmartSentinelEye.Integration.Tests.Builders.SystemVariables;
using SmartSentinelEye.Integration.Tests.Fixtures;
using SmartSentinelEye.LayoutComposition.Infrastructure.Broadcasting;

namespace SmartSentinelEye.Integration.Tests.Automation;

/// <summary>
/// Spec 296 T115, against the real Aspire stack (ADR-0103). Covers US1/US2
/// from spec.md §4's Gherkin block that are decisive at this layer:
/// US2-1 (round-trip, both targets), US2-2 (the whole journey: switch,
/// audit pair, hub frame), US2-3 (Next), US2-4/US2-5 (PD-1 last-writer-wins
/// in both directions), US2-6 (the race invariant), US2-7 (bad shapes),
/// US2-8 (cross-fab drop), US2-11 (403), US2-12/US2-13 (stale-scene drops).
/// US2-9/US2-10/US2-14 are Application-level only (plan.md §5's table) —
/// already covered by <c>WallSceneSwitchRequestedV1HandlerTests</c>.
///
/// <para>
/// Ingests via <c>POST /events/manual</c> rather than <c>PlantFloor</c>'s
/// MQTT path: the manual endpoint accepts an explicit <c>?fabId=</c>, which
/// US2-8 needs to fire a rule in a fab other than the wall's, and
/// <c>ManualIngestFabScopingIntegrationTests</c> already proves it requires
/// no pre-registered event source.
/// </para>
/// </summary>
[Collection(AspireCollection.Name)]
public sealed class RuleSwitchesAWallIntegrationTests(AspireFixture aspire) : IAsyncLifetime
{
    private const string MultiFabOperator = "op-multi@smart-sentinel-eye.test";
    private const string OperatorPassword = SeededCredentials.OpMulti;

    private static readonly TimeSpan EffectDeadline = TimeSpan.FromSeconds(60);

    public async ValueTask InitializeAsync()
    {
        await aspire.ResetLayoutCompositionAsync();
        await aspire.ResetAutomationAsync();
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    // ---- US2-1: both targets round-trip ---------------------------------------

    [Fact]
    public async Task US2_1_A_SwitchWallScene_rule_with_target_Layout_round_trips()
    {
        using var layouts = await aspire.CreateAdminClientAsync("layout-composition");
        using var rules = await aspire.CreateAdminClientAsync("automation");
        var a = await PublishedLayoutAsync(layouts);
        var b = await PublishedLayoutAsync(layouts);
        var wall = await CreateWallReturningIdAsync(layouts, [a, b]);
        var kind = UniqueKind();

        var name = UniqueRuleName();
        var created = await rules.PostAsJsonAsync(
            "/rules", SwitchWallSceneRuleBody(name, kind, "$.payload.line == 3", wall, "Layout", b));
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await BodyAsync(created));

        var action = (await ReadRuleAsync(rules, name)).GetProperty("action");
        action.GetProperty("kind").GetString().ShouldBe("SwitchWallScene");
        action.GetProperty("wall").GetGuid().ShouldBe(wall);
        action.GetProperty("sceneTarget").GetString().ShouldBe("Layout");
        action.GetProperty("targetLayout").GetGuid().ShouldBe(b);
    }

    [Fact]
    public async Task US2_1_A_SwitchWallScene_rule_with_target_Next_round_trips()
    {
        using var layouts = await aspire.CreateAdminClientAsync("layout-composition");
        using var rules = await aspire.CreateAdminClientAsync("automation");
        var a = await PublishedLayoutAsync(layouts);
        var b = await PublishedLayoutAsync(layouts);
        var wall = await CreateWallReturningIdAsync(layouts, [a, b]);

        var name = UniqueRuleName();
        var created = await rules.PostAsJsonAsync(
            "/rules", SwitchWallSceneRuleBody(name, UniqueKind(), "$.payload.line == 3", wall, "Next", null));
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await BodyAsync(created));

        var action = (await ReadRuleAsync(rules, name)).GetProperty("action");
        action.GetProperty("sceneTarget").GetString().ShouldBe("Next");
        action.GetProperty("targetLayout").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    // ---- US2-2: matching event switches the wall, audited, broadcast ----------

    [Fact]
    public async Task US2_2_A_matching_event_switches_the_wall_and_is_audited_and_broadcast()
    {
        using var layouts = await aspire.CreateAdminClientAsync("layout-composition");
        using var rules = await aspire.CreateAdminClientAsync("automation");
        using var events = await aspire.CreateAdminClientAsync("event-ingestion");
        var a = await PublishedLayoutAsync(layouts);
        var b = await PublishedLayoutAsync(layouts);
        var wall = await CreateWallReturningIdAsync(layouts, [a, b]);
        var kind = UniqueKind();

        await ActivateSwitchWallSceneRuleAsync(rules, UniqueRuleName(), kind, wall, "Layout", b);

        TaskCompletionSource<WallSceneChangedHubMessage> framed = new();
        await using var kiosk = await ListenForWallSceneChangedAsync(wall, framed);

        var ingested = await IngestManualAsync(events, kind, new IngestManualEventBodyBuilder().WithLine(3));
        ingested.StatusCode.ShouldBe(HttpStatusCode.Created, await BodyAsync(ingested));

        var state = await WaitForShowingAsync(layouts, wall, b);
        state.ShouldNotBeNull("the wall never switched — the journey from ingest to the wall is broken");
        state.Value.GetProperty("sceneVersion").GetInt64().ShouldBe(1L);

        using CancellationTokenSource budget = new(EffectDeadline);
        var frame = await framed.Task.WaitAsync(budget.Token);
        frame.Showing.ShouldBe(b);
        frame.SceneVersion.ShouldBe(1L);

        var audited = await PollForWallSceneChangedAuditAsync(wall);
        audited.Cause.ShouldBe("Rule");
        audited.Rule.ShouldNotBe(Guid.Empty);
        audited.RootIngestedAt.ShouldNotBeEmpty("without the moment the event was accepted, the switch cannot be timed");

        (await CountAuditRowsAsync("WallSceneSwitchRequestedV1", wall)).ShouldBeGreaterThanOrEqualTo(
            1, "the rule-switch request itself must be audited (FR-008)");
    }

    // ---- US2-3: Next from a rule ------------------------------------------------

    [Fact]
    public async Task US2_3_Next_from_a_rule_advances_the_scene()
    {
        using var layouts = await aspire.CreateAdminClientAsync("layout-composition");
        using var rules = await aspire.CreateAdminClientAsync("automation");
        using var events = await aspire.CreateAdminClientAsync("event-ingestion");
        var a = await PublishedLayoutAsync(layouts);
        var b = await PublishedLayoutAsync(layouts);
        var wall = await CreateWallReturningIdAsync(layouts, [a, b]);
        var kind = UniqueKind();

        await ActivateSwitchWallSceneRuleAsync(rules, UniqueRuleName(), kind, wall, "Next", null);
        (await IngestManualAsync(events, kind, new IngestManualEventBodyBuilder().WithLine(3))).EnsureSuccessStatusCode();

        (await WaitForShowingAsync(layouts, wall, b)).ShouldNotBeNull();
    }

    // ---- US2-4 / US2-5: last writer wins (PD-1) --------------------------------

    [Fact]
    public async Task US2_4_Manual_then_rule_the_rule_wins()
    {
        using var layouts = await aspire.CreateAdminClientAsync("layout-composition");
        using var rules = await aspire.CreateAdminClientAsync("automation");
        using var events = await aspire.CreateAdminClientAsync("event-ingestion");
        var a = await PublishedLayoutAsync(layouts);
        var b = await PublishedLayoutAsync(layouts);
        var wall = await CreateWallReturningIdAsync(layouts, [a, b]);
        var kind = UniqueKind();
        await ActivateSwitchWallSceneRuleAsync(rules, UniqueRuleName(), kind, wall, "Layout", b);

        (await IngestManualAsync(events, kind, new IngestManualEventBodyBuilder().WithLine(3))).EnsureSuccessStatusCode();
        (await WaitForShowingAsync(layouts, wall, b)).ShouldNotBeNull();

        await SwitchAsync(layouts, wall, await WallVersionAsync(layouts, wall), new SwitchWallBodyBuilder().ToLayout(a).Build());
        (await ReadWallAsync(layouts, wall)).GetProperty("showing").GetGuid().ShouldBe(a);

        (await IngestManualAsync(events, kind, new IngestManualEventBodyBuilder().WithLine(3))).EnsureSuccessStatusCode();
        (await WaitForShowingAsync(layouts, wall, b)).ShouldNotBeNull(
            "the rule firing again must win back over the earlier manual switch (PD-1)");
    }

    [Fact]
    public async Task US2_5_Rule_then_manual_the_manual_switch_sticks_until_the_rule_fires_again()
    {
        using var layouts = await aspire.CreateAdminClientAsync("layout-composition");
        using var rules = await aspire.CreateAdminClientAsync("automation");
        using var events = await aspire.CreateAdminClientAsync("event-ingestion");
        var a = await PublishedLayoutAsync(layouts);
        var b = await PublishedLayoutAsync(layouts);
        var wall = await CreateWallReturningIdAsync(layouts, [a, b]);
        var kind = UniqueKind();
        await ActivateSwitchWallSceneRuleAsync(rules, UniqueRuleName(), kind, wall, "Layout", b);

        (await IngestManualAsync(events, kind, new IngestManualEventBodyBuilder().WithLine(3))).EnsureSuccessStatusCode();
        (await WaitForShowingAsync(layouts, wall, b)).ShouldNotBeNull();

        var manual = await SwitchAsync(
            layouts,
            wall,
            await WallVersionAsync(layouts, wall),
            new SwitchWallBodyBuilder().ToLayout(a).Build());
        manual.StatusCode.ShouldBe(HttpStatusCode.OK, await BodyAsync(manual));

        await Task.Delay(TimeSpan.FromSeconds(3));
        (await ReadWallAsync(layouts, wall)).GetProperty("showing").GetGuid().ShouldBe(
            a, "a manual switch must stay in place until the rule fires again (PD-1)");
    }

    // ---- US2-6: concurrent manual + rule switch — an invariant, not an ordering ----

    /// <summary>
    /// Does not assert which of the two writes commits first — PD-1 names no
    /// precedence — only that whichever ordering happened left the wall in a
    /// state consistent with its own audit trail (spec.md's third bullet).
    /// </summary>
    [Fact]
    public async Task US2_6_A_concurrent_manual_and_rule_switch_leave_the_wall_consistent()
    {
        using var layouts = await aspire.CreateAdminClientAsync("layout-composition");
        using var rules = await aspire.CreateAdminClientAsync("automation");
        using var events = await aspire.CreateAdminClientAsync("event-ingestion");
        var a = await PublishedLayoutAsync(layouts);
        var b = await PublishedLayoutAsync(layouts);
        var wall = await CreateWallReturningIdAsync(layouts, [a, b]);
        var kind = UniqueKind();
        await ActivateSwitchWallSceneRuleAsync(rules, UniqueRuleName(), kind, wall, "Layout", b);

        var version = await WallVersionAsync(layouts, wall);

        var manual = SwitchAsync(layouts, wall, version, new SwitchWallBodyBuilder().ToLayout(b).Build());
        var ingest = IngestManualAsync(events, kind, new IngestManualEventBodyBuilder().WithLine(3));
        await Task.WhenAll(manual, ingest);

        // Let whichever ordering happened settle — the rule side is at least
        // one more async hop than the manual side even when it wins the race.
        var settled = await WaitForShowingAsync(layouts, wall, b);
        settled.ShouldNotBeNull("neither write ever landed, so this case establishes nothing");

        var finalState = await ReadWallAsync(layouts, wall);
        var finalVersion = finalState.GetProperty("sceneVersion").GetInt64();
        var showing = finalState.GetProperty("showing").GetGuid();

        await PollForAuditCountAtLeastAsync("WallSceneChangedV1", wall, atLeast: (int)finalVersion);
        var changedCount = await CountAuditRowsAsync("WallSceneChangedV1", wall);
        changedCount.ShouldBe(
            (int)finalVersion,
            "the number of WallSceneChangedV1 rows must equal the sceneVersion delta in every ordering");

        var lastCurrentLayout = await LastWallSceneChangedCurrentLayoutAsync(wall);
        showing.ShouldBe(
            lastCurrentLayout,
            "Showing must equal the CurrentLayout of the last WallSceneChangedV1, whichever write committed first");
    }

    // ---- US2-7: bad request shapes ---------------------------------------------

    [Fact]
    public async Task US2_7_No_wallIdentifier_is_refused_with_400()
    {
        using var rules = await aspire.CreateAdminClientAsync("automation");
        var refused = await rules.PostAsJsonAsync(
            "/rules", SwitchWallSceneRuleBody(UniqueRuleName(), UniqueKind(), "$.payload.line == 3", null, "Layout", Guid.CreateVersion7()));
        await AssertRuleInvalidInputAsync(refused);
    }

    [Fact]
    public async Task US2_7_A_sceneTarget_that_is_not_Next_or_Layout_is_refused_with_400()
    {
        using var rules = await aspire.CreateAdminClientAsync("automation");
        var refused = await rules.PostAsJsonAsync(
            "/rules", SwitchWallSceneRuleBody(UniqueRuleName(), UniqueKind(), "$.payload.line == 3", Guid.CreateVersion7(), "Sideways", null));
        await AssertRuleInvalidInputAsync(refused);
    }

    [Fact]
    public async Task US2_7_Layout_with_no_targetLayoutIdentifier_is_refused_with_400()
    {
        using var rules = await aspire.CreateAdminClientAsync("automation");
        var refused = await rules.PostAsJsonAsync(
            "/rules", SwitchWallSceneRuleBody(UniqueRuleName(), UniqueKind(), "$.payload.line == 3", Guid.CreateVersion7(), "Layout", null));
        await AssertRuleInvalidInputAsync(refused);
    }

    [Fact]
    public async Task US2_7_Next_with_a_targetLayoutIdentifier_is_refused_with_400()
    {
        using var rules = await aspire.CreateAdminClientAsync("automation");
        var refused = await rules.PostAsJsonAsync(
            "/rules", SwitchWallSceneRuleBody(UniqueRuleName(), UniqueKind(), "$.payload.line == 3", Guid.CreateVersion7(), "Next", Guid.CreateVersion7()));
        await AssertRuleInvalidInputAsync(refused);
    }

    [Fact]
    public async Task US2_7_An_empty_guid_for_wall_is_refused_with_400()
    {
        using var rules = await aspire.CreateAdminClientAsync("automation");
        var refused = await rules.PostAsJsonAsync(
            "/rules", SwitchWallSceneRuleBody(UniqueRuleName(), UniqueKind(), "$.payload.line == 3", Guid.Empty, "Layout", Guid.CreateVersion7()));
        await AssertRuleInvalidInputAsync(refused);
    }

    private static async Task AssertRuleInvalidInputAsync(HttpResponseMessage refused)
    {
        refused.StatusCode.ShouldBe(HttpStatusCode.BadRequest, await BodyAsync(refused));
        (await refused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString()
            .ShouldBe("RULE_INVALID_INPUT");
    }

    // ---- US2-8: a rule in another fab cannot move the wall ---------------------

    /// <summary>
    /// Synced on a control effect (a <c>SetVariableValue</c> rule on the same
    /// event, same fab) rather than a bare sleep — mirrors
    /// <c>EventReachesItsEffectsTests.An_event_changes_only_the_variable_whose_rule_matches_it</c>.
    /// Once the control variable has moved, Automation's single fan-out pass
    /// over this event has already evaluated and published for the
    /// cross-fab rule too; polling for its audit row below additionally
    /// confirms LayoutComposition's side has had the request to refuse.
    /// </summary>
    [Fact]
    public async Task US2_8_A_rule_in_another_fab_cannot_move_the_wall()
    {
        using var layouts = await aspire.CreateAdminClientAsync("layout-composition");
        using var rules = await aspire.CreateAuthenticatedClientAsync(
            "automation", MultiFabOperator, OperatorPassword);
        using var variables = await aspire.CreateAuthenticatedClientAsync(
            "system-variables", MultiFabOperator, OperatorPassword);
        using var events = await aspire.CreateAuthenticatedClientAsync(
            "event-ingestion", MultiFabOperator, OperatorPassword);

        var a = await PublishedLayoutAsync(layouts);
        var b = await PublishedLayoutAsync(layouts);
        var wall = await CreateWallReturningIdAsync(layouts, [a, b]); // munich

        var kind = UniqueKind();
        var control = $"ctrl{Guid.NewGuid():N}"[..16];
        await DefineVariableAsync(variables, control, "0");

        await ActivateSwitchWallSceneRuleAsync(
            rules, UniqueRuleName(), kind, wall, "Layout", b, fab: "dresden");
        await ActivateSetVariableRuleAsync(rules, UniqueRuleName(), kind, control, fab: "dresden");

        (await IngestManualAsync(events, kind, new IngestManualEventBodyBuilder().WithLine(3), fab: "dresden")).EnsureSuccessStatusCode();

        var observed = await WaitForVariableAsync(variables, control, "1");
        observed.ShouldBe("1", "the control effect never arrived, so this case establishes nothing");

        // Give LayoutComposition's side the same chance to have processed
        // the (refused) request as the control effect just proved Automation
        // had to publish it.
        await PollForAuditCountAtLeastAsync("WallSceneSwitchRequestedV1", wall, atLeast: 1);
        await Task.Delay(TimeSpan.FromSeconds(2));

        (await ReadWallAsync(layouts, wall)).GetProperty("showing").GetGuid().ShouldBe(
            a, "a rule in another fab must not move this wall");
        (await CountAuditRowsAsync("WallSceneChangedV1", wall)).ShouldBe(
            0, "no WallSceneChangedV1 may be published for a cross-fab drop");
    }

    // ---- US2-11: auth ------------------------------------------------------------

    [Fact]
    public async Task US2_11_A_caller_without_sse_rules_write_is_refused_with_403()
    {
        var enrolled = await EnrollKioskAsync();
        var kioskToken = await ClientCredentialsTokenAsync(enrolled.ClientId, enrolled.ClientSecret);
        using var kiosk = aspire.CreateServiceClient("automation");
        kiosk.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", kioskToken);

        var refused = await kiosk.PostAsJsonAsync(
            "/rules",
            SwitchWallSceneRuleBody(
                UniqueRuleName(), UniqueKind(), "$.payload.line == 3", Guid.CreateVersion7(), "Next", null));

        refused.StatusCode.ShouldBe(HttpStatusCode.Forbidden, await BodyAsync(refused));
    }

    // ---- US2-12 / US2-13: stale target drops ------------------------------------

    [Fact]
    public async Task US2_12_A_target_no_longer_in_the_wall_scenes_is_dropped()
    {
        using var layouts = await aspire.CreateAdminClientAsync("layout-composition");
        using var rules = await aspire.CreateAdminClientAsync("automation");
        using var events = await aspire.CreateAdminClientAsync("event-ingestion");
        var a = await PublishedLayoutAsync(layouts);
        var b = await PublishedLayoutAsync(layouts);
        var c = await PublishedLayoutAsync(layouts);
        var wall = await CreateWallReturningIdAsync(layouts, [a, b]);
        var kind = UniqueKind();

        // c is never a scene of this wall.
        await ActivateSwitchWallSceneRuleAsync(rules, UniqueRuleName(), kind, wall, "Layout", c);

        (await IngestManualAsync(events, kind, new IngestManualEventBodyBuilder().WithLine(3))).EnsureSuccessStatusCode();
        await PollForAuditCountAtLeastAsync("WallSceneSwitchRequestedV1", wall, atLeast: 1);
        await Task.Delay(TimeSpan.FromSeconds(2));

        (await ReadWallAsync(layouts, wall)).GetProperty("showing").GetGuid().ShouldBe(a);
        (await CountAuditRowsAsync("WallSceneChangedV1", wall)).ShouldBe(0);
    }

    [Fact]
    public async Task US2_13_A_target_that_is_no_longer_Published_is_dropped()
    {
        using var layouts = await aspire.CreateAdminClientAsync("layout-composition");
        using var rules = await aspire.CreateAdminClientAsync("automation");
        using var events = await aspire.CreateAdminClientAsync("event-ingestion");
        var a = await PublishedLayoutAsync(layouts);
        var b = await PublishedLayoutAsync(layouts);
        var wall = await CreateWallReturningIdAsync(layouts, [a, b]);
        await RevertToDraftAsync(layouts, b);
        var kind = UniqueKind();

        await ActivateSwitchWallSceneRuleAsync(rules, UniqueRuleName(), kind, wall, "Layout", b);

        (await IngestManualAsync(events, kind, new IngestManualEventBodyBuilder().WithLine(3))).EnsureSuccessStatusCode();
        await PollForAuditCountAtLeastAsync("WallSceneSwitchRequestedV1", wall, atLeast: 1);
        await Task.Delay(TimeSpan.FromSeconds(2));

        (await ReadWallAsync(layouts, wall)).GetProperty("showing").GetGuid().ShouldBe(a);
        (await CountAuditRowsAsync("WallSceneChangedV1", wall)).ShouldBe(0);
    }

    // ---- arranging: layouts / walls (mirrors WallEndpointsTests) ---------------

    private Task<Guid> PublishedLayoutAsync(HttpClient layouts, string fab = "munich") =>
        LayoutRequests.PublishedLayoutAsync(aspire, layouts, "W296", fab, CancellationToken.None);

    private static async Task RevertToDraftAsync(HttpClient layouts, Guid layoutIdentifier)
    {
        var reverted = await LayoutRequests.PostAsync(layouts, layoutIdentifier, "revisions/1/revert");
        reverted.EnsureSuccessStatusCode();
    }

    private static async Task<Guid> CreateWallReturningIdAsync(HttpClient layouts, IReadOnlyList<Guid> scenes)
    {
        var created = await LayoutRequests.CreateWallAsync(layouts, UniqueWallName(), scenes, null, CancellationToken.None);
        created.EnsureSuccessStatusCode();
        return await created.Content.ReadFromJsonAsync<Guid>();
    }

    private static async Task<int> WallVersionAsync(HttpClient layouts, Guid wall) =>
        (await ReadWallAsync(layouts, wall)).GetProperty("version").GetInt32();

    private static async Task<JsonElement> ReadWallAsync(HttpClient layouts, Guid wall)
    {
        var fetched = await layouts.GetAsync($"/walls/{wall}");
        fetched.EnsureSuccessStatusCode();
        return await fetched.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static Task<HttpResponseMessage> SwitchAsync(HttpClient layouts, Guid wall, int version, object body)
    {
        HttpRequestMessage request = new(HttpMethod.Post, $"/walls/{wall}/switch")
        {
            Content = JsonContent.Create(body),
        };
        request.Headers.TryAddWithoutValidation("If-Match", $"\"{version}\"");
        return layouts.SendAsync(request);
    }

    /// <summary>Polls <c>/walls/{wall}</c> until <c>showing</c> equals <paramref name="expected"/>.</summary>
    private static async Task<JsonElement?> WaitForShowingAsync(HttpClient layouts, Guid wall, Guid expected)
    {
        var deadline = DateTimeOffset.UtcNow + EffectDeadline;
        while (DateTimeOffset.UtcNow < deadline)
        {
            var body = await ReadWallAsync(layouts, wall);
            if (body.GetProperty("showing").GetGuid() == expected)
            {
                return body;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(250));
        }

        return null;
    }

    private static string UniqueWallName() => $"Wall296-{Guid.NewGuid():N}"[..16];

    // ---- arranging: rules --------------------------------------------------------

    private static CreateRuleBody SwitchWallSceneRuleBody(
        string name, string triggerKind, string predicate, Guid? wall, string sceneTarget, Guid? targetLayout) =>
        new CreateRuleBodyBuilder()
            .WithName(name)
            .WithTriggerSource("manual")
            .WithTriggerKind(triggerKind)
            .WithPredicate(predicate)
            .WithActionType("SwitchWallScene")
            .WithVariableName((string?)null)
            .WithValueExpression((string?)null)
            .WithOverlayIdentifier((Guid?)null)
            .WithDurationMs((int?)null)
            .WithWallIdentifier(wall)
            .WithSceneTarget(sceneTarget)
            .WithTargetLayoutIdentifier(targetLayout)
            .Build();

    private static CreateRuleBody SetVariableRuleBody(
        string name, string triggerKind, string predicate, string variable) =>
        new CreateRuleBodyBuilder()
            .WithName(name)
            .WithTriggerSource("manual")
            .WithTriggerKind(triggerKind)
            .WithPredicate(predicate)
            .WithActionType("SetVariableValue")
            .WithVariableName(variable)
            .WithValueExpression("1")
            .WithOverlayIdentifier((Guid?)null)
            .WithDurationMs((int?)null)
            .WithWallIdentifier((Guid?)null)
            .WithSceneTarget((string?)null)
            .WithTargetLayoutIdentifier((Guid?)null)
            .Build();

    private static async Task<string> ActivateSwitchWallSceneRuleAsync(
        HttpClient rules, string name, string triggerKind, Guid wall, string sceneTarget, Guid? targetLayout,
        string fab = "munich") =>
        await ActivateAsync(
            rules, name,
            SwitchWallSceneRuleBody(name, triggerKind, "$.payload.line == 3", wall, sceneTarget, targetLayout),
            fab);

    private static async Task<string> ActivateSetVariableRuleAsync(
        HttpClient rules, string name, string triggerKind, string variable, string fab = "munich") =>
        await ActivateAsync(
            rules, name, SetVariableRuleBody(name, triggerKind, "$.payload.line == 3", variable), fab);

    private static async Task<string> ActivateAsync(HttpClient rules, string name, object definition, string fab)
    {
        var created = await rules.PostAsJsonAsync($"/rules?fabId={fab}", definition);
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await BodyAsync(created));

        var version = await VersionOfAsync(rules, name, fab);

        using HttpRequestMessage publish = new(HttpMethod.Post, $"/rules/{name}/publish?fabId={fab}");
        publish.Headers.TryAddWithoutValidation("If-Match", $"\"{version}\"");
        var published = await rules.SendAsync(publish);
        published.EnsureSuccessStatusCode();

        var body = await ReadRuleAsync(rules, name, fab);
        body.GetProperty("state").GetString().ShouldBe("Active");

        return name;
    }

    private static async Task<int> VersionOfAsync(HttpClient rules, string name, string fab) =>
        (await ReadRuleAsync(rules, name, fab)).GetProperty("version").GetInt32();

    private static async Task<JsonElement> ReadRuleAsync(HttpClient rules, string name, string fab = "munich")
    {
        var fetched = await rules.GetAsync($"/rules/{name}?fabId={fab}");
        fetched.EnsureSuccessStatusCode();
        return await fetched.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static string UniqueRuleName() => $"switch{Guid.NewGuid():N}"[..18];

    private static string UniqueKind() => $"LineStop{Guid.NewGuid():N}"[..24];

    // ---- arranging: event ingestion ----------------------------------------------

    private static Task<HttpResponseMessage> IngestManualAsync(
        HttpClient events, string kind, IngestManualEventBodyBuilder builder, string? fab = null)
    {
        var body = builder
            .WithDeviceId("spec296-device")
            .WithKind(kind)
            .WithOccurredAt(DateTimeOffset.UtcNow)
            .Build();

        return EventRequests.IngestManualAsync(events, body, fab, null, CancellationToken.None);
    }

    // ---- arranging: system variables (US2-8's control effect) --------------------

    private static async Task DefineVariableAsync(HttpClient variables, string name, string initial)
    {
        var body = new DefineVariableBodyBuilder()
            .WithName(name)
            .WithType("Number")
            .WithInitialValue(initial)
            .WithTruthyLabel((string?)null)
            .WithFalsyLabel((string?)null)
            .Build();
        var defined = await VariableRequests.DefineAsync(variables, body, "/system-variables?fabId=dresden", CancellationToken.None);

        defined.EnsureSuccessStatusCode();
    }

    private static async Task<string?> WaitForVariableAsync(HttpClient variables, string name, string expected)
    {
        var deadline = DateTimeOffset.UtcNow + EffectDeadline;
        string? observed = null;
        while (DateTimeOffset.UtcNow < deadline)
        {
            observed = await ReadVariableAsync(variables, name);
            if (observed == expected)
            {
                return observed;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(250));
        }

        return observed;
    }

    private static async Task<string?> ReadVariableAsync(HttpClient variables, string name)
    {
        var fetched = await variables.GetAsync($"/system-variables/{name}?fabId=dresden");
        if (!fetched.IsSuccessStatusCode)
        {
            return null;
        }

        var body = await fetched.Content.ReadFromJsonAsync<JsonElement>();
        return body.TryGetProperty("value", out var value) ? value.GetString() : null;
    }

    // ---- arranging: auth (mirrors WallEndpointsTests' kiosk helpers) -------------

    private async Task<(string ClientId, string ClientSecret)> EnrollKioskAsync()
    {
        using var identity = await aspire.CreateAdminClientAsync("identity");
        var name = $"t296-rule-{Guid.CreateVersion7():N}";

        var enrolled = await IdentityRequests.EnrollKioskAsync(identity, name, "munich", CancellationToken.None);
        enrolled.StatusCode.ShouldBe(HttpStatusCode.Created, await BodyAsync(enrolled));

        var body = await enrolled.Content.ReadFromJsonAsync<JsonElement>();
        return (body.GetProperty("clientId").GetString()!, body.GetProperty("clientSecret").GetString()!);
    }

    private async Task<string> ClientCredentialsTokenAsync(string clientId, string clientSecret)
    {
        using var keycloak = aspire.CreateKeycloakClient();
        using FormUrlEncodedContent form = new(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = clientId,
            ["client_secret"] = clientSecret,
        });

        var token = await keycloak.PostAsync(
            "/realms/smart-sentinel-eye/protocol/openid-connect/token", form);
        token.EnsureSuccessStatusCode();

        return (await token.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("access_token").GetString()!;
    }

    // ---- observing: the hub -------------------------------------------------------

    private async Task<HubConnection> ListenForWallSceneChangedAsync(
        Guid wall, TaskCompletionSource<WallSceneChangedHubMessage> changed)
    {
        var token = await aspire.GetAdminAccessTokenAsync();

        var kiosk = new HubConnectionBuilder()
            .WithUrl(
                aspire.HubUri("layout-composition", LayoutLifecycleHub.Path),
                options => options.AccessTokenProvider = () => Task.FromResult<string?>(token))
            .Build();

        kiosk.On<JsonElement>(
            nameof(ILayoutLifecycleClient.WallSceneChanged),
            frame =>
            {
                if (frame.GetProperty("wall").GetGuid() == wall)
                {
                    changed.TrySetResult(new WallSceneChangedHubMessage(
                        wall,
                        frame.GetProperty("showing").GetGuid(),
                        frame.GetProperty("sceneVersion").GetInt64()));
                }
            });

        await kiosk.StartAsync();
        return kiosk;
    }

    // ---- observing: audit ----------------------------------------------------------

    private async Task<(string Cause, Guid Rule, string RootIngestedAt)> PollForWallSceneChangedAuditAsync(Guid wall)
    {
        const string sql = """
            SELECT (payload->>'Cause') || '|' || (payload->>'Rule') || '|'
                || COALESCE(payload->'Metadata'->>'RootIngestedAt', '') AS "Value"
            FROM audit_events
            WHERE event_kind = {0}
              AND payload->>'Wall' = {1}
            ORDER BY occurred_at DESC
            """;

        for (var attempt = 0; attempt < 120; attempt++)
        {
            await using var context = await aspire.CreateAuditObservabilityDbContextAsync();
            var rows = await context.Database
                .SqlQueryRaw<string>(sql, "WallSceneChangedV1", wall.ToString())
                .ToListAsync();

            if (rows.Count > 0)
            {
                var parts = rows[0].Split('|');
                return (parts[0], Guid.Parse(parts[1]), parts[2]);
            }

            await Task.Delay(TimeSpan.FromMilliseconds(500));
        }

        throw new TimeoutException($"No WallSceneChangedV1 audit row for wall {wall} within 60s.");
    }

    private async Task<Guid> LastWallSceneChangedCurrentLayoutAsync(Guid wall)
    {
        const string sql = """
            SELECT payload->>'CurrentLayout' AS "Value"
            FROM audit_events
            WHERE event_kind = {0}
              AND payload->>'Wall' = {1}
            ORDER BY occurred_at DESC
            """;

        await using var context = await aspire.CreateAuditObservabilityDbContextAsync();
        var rows = await context.Database
            .SqlQueryRaw<string>(sql, "WallSceneChangedV1", wall.ToString())
            .ToListAsync();

        return Guid.Parse(rows[0]);
    }

    private async Task<int> CountAuditRowsAsync(string eventKind, Guid wall)
    {
        await using var context = await aspire.CreateAuditObservabilityDbContextAsync();

        var rows = await context.Database
            .SqlQuery<int>($"""
                SELECT count(*)::int AS "Value"
                FROM audit_events
                WHERE event_kind = {eventKind}
                  AND payload->>'Wall' = {wall.ToString()}
                """)
            .ToListAsync();

        return rows[0];
    }

    private async Task PollForAuditCountAtLeastAsync(string eventKind, Guid wall, int atLeast)
    {
        for (var attempt = 0; attempt < 120; attempt++)
        {
            if (await CountAuditRowsAsync(eventKind, wall) >= atLeast)
            {
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(500));
        }

        throw new TimeoutException($"{eventKind} audit row for wall {wall} never reached count {atLeast} within 60s.");
    }

    private static async Task<string> BodyAsync(HttpResponseMessage response) =>
        $"body: {await response.Content.ReadAsStringAsync()}";
}
