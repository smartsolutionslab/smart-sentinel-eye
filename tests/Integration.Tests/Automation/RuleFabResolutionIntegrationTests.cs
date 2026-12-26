using System.Text.Json;
using SmartSentinelEye.Integration.Tests.Builders.Automation;
using SmartSentinelEye.Integration.Tests.Fixtures;

namespace SmartSentinelEye.Integration.Tests.Automation;

/// <summary>
/// Spec 013 T036 — the fab-resolution decision table (ADR-0114) over real
/// HTTP, for a caller who holds more than one fab.
///
/// <para>
/// <c>FabResolutionTests</c> drives all four rows against synthetic
/// principals, and <c>CrossFabEvaluationIntegrationTests</c> covers the
/// single-fab inference path. What neither could reach was the multi-fab
/// branch: until the realm gained <c>/fabs/dresden</c> and
/// <c>op-multi@smart-sentinel-eye.test</c>, no principal existed that could
/// take it. It was the branch most likely to regress unnoticed, because
/// nothing could exercise it.
/// </para>
/// </summary>
[Collection(AspireCollection.Name)]
public sealed class RuleFabResolutionIntegrationTests(AspireFixture aspire) : IAsyncLifetime
{
    private const string MultiFabOperator = "op-multi@smart-sentinel-eye.test";
    private const string DresdenOperator = "op-dresden@dresden.test";
    private const string MultiFabOperatorPassword = SeededCredentials.OpMulti;
    private const string DresdenOperatorPassword = SeededCredentials.OpDresden;

    public async ValueTask InitializeAsync() => await aspire.ResetAutomationAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task A_multi_fab_operator_authoring_without_naming_a_fab_is_refused()
    {
        // Not inferred, and not tie-broken: either would place the rule in a
        // fab the operator never chose (ADR-0114).
        using var rules = await ClientFor(MultiFabOperator, MultiFabOperatorPassword);

        var refused = await rules.PostAsJsonAsync("/rules", RuleBody(UniqueName()));

        refused.StatusCode.ShouldBe(HttpStatusCode.BadRequest, await BodyAsync(refused));
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("title").GetString().ShouldBe("RULE_FAB_REQUIRED");
    }

    [Fact]
    public async Task A_multi_fab_operator_naming_one_of_their_fabs_is_accepted()
    {
        using var rules = await ClientFor(MultiFabOperator, MultiFabOperatorPassword);
        var name = UniqueName();

        var created = await rules.PostAsJsonAsync($"/rules?fabId=dresden", RuleBody(name));

        created.StatusCode.ShouldBe(HttpStatusCode.Created, await BodyAsync(created));

        var read = await rules.GetAsync($"/rules/{name}?fabId=dresden");
        read.StatusCode.ShouldBe(HttpStatusCode.OK, await BodyAsync(read));
        var rule = await read.Content.ReadFromJsonAsync<JsonElement>();
        rule.GetProperty("fab").GetString().ShouldBe("dresden");
    }

    [Fact]
    public async Task Naming_a_fab_the_caller_does_not_hold_is_refused()
    {
        // The dresden-only operator against munich: 403, not 404. Nothing is
        // being hidden here — the caller named a fab, and the answer is about
        // the fab, not about whether a rule exists in it.
        using var rules = await ClientFor(DresdenOperator, DresdenOperatorPassword);

        var refused = await rules.PostAsJsonAsync("/rules?fabId=munich", RuleBody(UniqueName()));

        refused.StatusCode.ShouldBe(HttpStatusCode.Forbidden, await BodyAsync(refused));
    }

    [Fact]
    public async Task A_single_fab_operator_still_has_their_fab_inferred()
    {
        // The row that already worked, re-asserted from a second fab: it must
        // infer dresden, not the munich that everything else defaults to.
        using var rules = await ClientFor(DresdenOperator, DresdenOperatorPassword);
        var name = UniqueName();

        var created = await rules.PostAsJsonAsync("/rules", RuleBody(name));
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await BodyAsync(created));

        var read = await rules.GetAsync($"/rules/{name}");
        var rule = await read.Content.ReadFromJsonAsync<JsonElement>();
        rule.GetProperty("fab").GetString().ShouldBe("dresden");
    }

    /// <summary>
    /// The 400 introduced with the per-fab unique index: a name is unique
    /// within a fab, so a caller holding two fabs that each contain it has
    /// asked a question with two answers. Before this account existed the
    /// path could only be reached in a unit test.
    /// </summary>
    [Fact]
    public async Task A_name_held_in_two_of_the_callers_fabs_is_refused_as_ambiguous()
    {
        using var rules = await ClientFor(MultiFabOperator, MultiFabOperatorPassword);
        var shared = UniqueName();

        (await rules.PostAsJsonAsync($"/rules?fabId=munich", RuleBody(shared)))
            .StatusCode.ShouldBe(HttpStatusCode.Created);
        (await rules.PostAsJsonAsync($"/rules?fabId=dresden", RuleBody(shared)))
            .StatusCode.ShouldBe(HttpStatusCode.Created);

        var ambiguous = await rules.GetAsync($"/rules/{shared}");

        ambiguous.StatusCode.ShouldBe(HttpStatusCode.BadRequest, await BodyAsync(ambiguous));
        var problem = await ambiguous.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("title").GetString().ShouldBe("RULE_FAB_AMBIGUOUS");
        // Names the candidates, so the caller can retry without guessing.
        var detail = problem.GetProperty("detail").GetString()!;
        detail.ShouldContain("dresden");
        detail.ShouldContain("munich");
    }

    [Fact]
    public async Task Naming_the_fab_resolves_the_ambiguity()
    {
        using var rules = await ClientFor(MultiFabOperator, MultiFabOperatorPassword);
        var shared = UniqueName();

        await rules.PostAsJsonAsync($"/rules?fabId=munich", RuleBody(shared));
        await rules.PostAsJsonAsync($"/rules?fabId=dresden", RuleBody(shared));

        var resolved = await rules.GetAsync($"/rules/{shared}?fabId=munich");

        resolved.StatusCode.ShouldBe(HttpStatusCode.OK, await BodyAsync(resolved));
        var rule = await resolved.Content.ReadFromJsonAsync<JsonElement>();
        rule.GetProperty("fab").GetString().ShouldBe("munich");
    }

    [Fact]
    public async Task The_listing_spans_every_fab_the_caller_holds()
    {
        using var rules = await ClientFor(MultiFabOperator, MultiFabOperatorPassword);
        var inMunich = UniqueName();
        var inDresden = UniqueName();

        await rules.PostAsJsonAsync($"/rules?fabId=munich", RuleBody(inMunich));
        await rules.PostAsJsonAsync($"/rules?fabId=dresden", RuleBody(inDresden));

        var listed = await rules.GetAsync("/rules");
        listed.StatusCode.ShouldBe(HttpStatusCode.OK, await BodyAsync(listed));

        var page = await listed.Content.ReadFromJsonAsync<JsonElement>();
        string[] names = [.. page.EnumerateArray().Select(row => row.GetProperty("name").GetString()!)];

        names.ShouldContain(inMunich);
        names.ShouldContain(inDresden);
    }

    private async Task<HttpClient> ClientFor(string username, string password) =>
        await aspire.CreateAuthenticatedClientAsync("automation", username, password);

    private static CreateRuleBody RuleBody(string name) =>
        new CreateRuleBodyBuilder()
            .WithName(name)
            .WithTriggerSource("plc")
            .WithTriggerKind("PlcCycleStart")
            .WithPredicate("$.payload.cycleTime <= 30")
            .WithActionType("SetVariableValue")
            .WithVariableName("oeeLine1")
            .WithValueExpression("100 - $.payload.cycleTime * 2")
            .WithOverlayIdentifier((Guid?)null)
            .WithDurationMs((int?)null)
            .Build();

    private static string UniqueName() => $"r-{Guid.NewGuid():N}"[..12];

    private async Task<string> BodyAsync(HttpResponseMessage response) =>
        $"body: {await response.Content.ReadAsStringAsync()}{Environment.NewLine}" +
        $"automation log:{Environment.NewLine}{aspire.RecentLogs("automation")}";
}
