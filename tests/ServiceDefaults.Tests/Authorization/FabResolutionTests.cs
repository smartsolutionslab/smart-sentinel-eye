using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using SmartSentinelEye.ServiceDefaults.Authorization;

namespace SmartSentinelEye.ServiceDefaults.Tests.Authorization;

/// <summary>
/// The ADR-0114 decision table, exercised directly.
///
/// <para>
/// These originally existed because the multi-fab rows had no reachable user:
/// the realm defined one fab group, so FR-009 — refuse a multi-fab operator
/// who names no fab — could not be driven through an integration test at all.
/// The realm now seeds <c>/fabs/dresden</c> and
/// <c>op-multi@smart-sentinel-eye.test</c>, and
/// <c>RuleFabResolutionIntegrationTests</c> covers the same rows over HTTP.
/// </para>
///
/// <para>
/// They are kept rather than folded into that suite: driving the table
/// directly costs milliseconds and no stack, and it distinguishes a bug in
/// the decision from a bug in the plumbing around it.
/// </para>
/// </summary>
public class FabResolutionTests
{
    private const string Ambiguous = "RULE_FAB_REQUIRED";

    // ---- writes: exactly one fab, or a refusal ----

    [Fact]
    public async Task One_fab_and_none_named_is_inferred()
    {
        var resolution = await FabResolution.ResolveForWriteAsync(
            With("/fabs/munich"), fabId: "", new DefaultFabAuthorizationGuard(), Ambiguous, default);

        resolution.IsSuccess.ShouldBeTrue();
        resolution.Value.ShouldBe("munich");
    }

    [Fact]
    public async Task One_fab_and_that_fab_named_is_accepted()
    {
        var resolution = await FabResolution.ResolveForWriteAsync(
            With("/fabs/munich"), fabId: "munich", new DefaultFabAuthorizationGuard(), Ambiguous, default);

        resolution.IsSuccess.ShouldBeTrue();
        resolution.Value.ShouldBe("munich");
    }

    // The row with no reachable user, and the reason this file exists.
    [Fact]
    public async Task Several_fabs_and_none_named_is_refused_rather_than_guessed()
    {
        var resolution = await FabResolution.ResolveForWriteAsync(
            With("/fabs/munich", "/fabs/dresden"), fabId: "", new DefaultFabAuthorizationGuard(), Ambiguous, default);

        resolution.IsFailure.ShouldBeTrue();
        var result = resolution.Error.ShouldBeOfType<ProblemHttpResult>();
        result.StatusCode.ShouldBe(StatusCodes.Status400BadRequest);
        result.ProblemDetails.Title.ShouldBe(Ambiguous);
    }

    [Fact]
    public async Task Several_fabs_and_one_of_theirs_named_is_accepted()
    {
        var resolution = await FabResolution.ResolveForWriteAsync(
            With("/fabs/munich", "/fabs/dresden"), fabId: "dresden", new DefaultFabAuthorizationGuard(), Ambiguous, default);

        resolution.IsSuccess.ShouldBeTrue();
        resolution.Value.ShouldBe("dresden");
    }

    [Fact]
    public async Task Naming_a_fab_the_caller_lacks_is_refused()
    {
        await Should.ThrowAsync<FabAuthorizationException>(() =>
            FabResolution.ResolveForWriteAsync(
                With("/fabs/munich"), fabId: "dresden", new DefaultFabAuthorizationGuard(), Ambiguous, default));
    }

    [Fact]
    public async Task A_caller_assigned_to_no_fab_is_refused_on_a_write()
    {
        // Refused, not answered with a default. An operator in no fab is a
        // misconfiguration and should look like one.
        await Should.ThrowAsync<FabAuthorizationException>(() =>
            FabResolution.ResolveForWriteAsync(
                With("/operators"), fabId: "", new DefaultFabAuthorizationGuard(), Ambiguous, default));
    }

    /// <summary>
    /// The refusal must not name a fab, because the caller never named one.
    /// This used to be expressed by pushing the literal <c>"none"</c> through
    /// the guard, so the 403 read as though they had asked for a fab called
    /// "none" — a resource that does not exist, in a message meant to explain
    /// why they were refused.
    /// </summary>
    [Fact]
    public async Task The_no_fab_refusal_does_not_invent_a_fab_name()
    {
        var refusal = await Should.ThrowAsync<FabAuthorizationException>(() =>
            FabResolution.ResolveForWriteAsync(
                With("/operators"), fabId: "", new DefaultFabAuthorizationGuard(), Ambiguous, default));

        refusal.FabId.ShouldBeNull();
        refusal.Message.ShouldNotContain("none");
    }

    // ---- reads: every fab the caller holds, no choice required ----

    [Fact]
    public async Task A_read_spans_every_fab_the_caller_holds()
    {
        var fabs = await FabResolution.ResolveForReadAsync(
            With("/fabs/munich", "/fabs/dresden"), fabId: "", new DefaultFabAuthorizationGuard(), default);

        // No RULE_FAB_REQUIRED here: listing does not have to choose, which is
        // the deliberate asymmetry with a write.
        fabs.ShouldBe(["munich", "dresden"], ignoreOrder: true);
    }

    [Fact]
    public async Task A_read_narrowed_to_one_fab_returns_only_that_one()
    {
        var fabs = await FabResolution.ResolveForReadAsync(
            With("/fabs/munich", "/fabs/dresden"), fabId: "munich", new DefaultFabAuthorizationGuard(), default);

        fabs.ShouldBe(["munich"]);
    }

    [Fact]
    public async Task A_read_narrowed_to_a_fab_the_caller_lacks_is_refused()
    {
        await Should.ThrowAsync<FabAuthorizationException>(() =>
            FabResolution.ResolveForReadAsync(
                With("/fabs/munich"), fabId: "berlin", new DefaultFabAuthorizationGuard(), default));
    }

    [Fact]
    public async Task A_caller_assigned_to_no_fab_is_refused_on_a_read()
    {
        await Should.ThrowAsync<FabAuthorizationException>(() =>
            FabResolution.ResolveForReadAsync(
                With(), fabId: "", new DefaultFabAuthorizationGuard(), default));
    }

    // ---- reads: one odd group costs that group only ----

    [Fact]
    public void A_name_the_context_cannot_parse_is_left_out()
    {
        var usable = FabResolution.ParseUsable(["munich", "odd", "dresden"], ParseAllButOdd, "PROBE_FAB_REQUIRED");

        usable.Value.ShouldBe(["MUNICH", "DRESDEN"]);
    }

    [Fact]
    public void With_no_usable_name_left_the_contexts_code_and_detail_are_answered()
    {
        var usable = FabResolution.ParseUsable(["odd"], ParseAllButOdd, "PROBE_FAB_REQUIRED", "Nothing usable.");

        var problem = usable.Error.ShouldBeOfType<ProblemHttpResult>();
        problem.StatusCode.ShouldBe(StatusCodes.Status400BadRequest);
        problem.ProblemDetails.Title.ShouldBe("PROBE_FAB_REQUIRED");
        problem.ProblemDetails.Detail.ShouldBe("Nothing usable.");
    }

    private static string ParseAllButOdd(string name) =>
        name == "odd" ? throw new ArgumentException("not a fab name", nameof(name)) : name.ToUpperInvariant();

    private static ClaimsPrincipal With(params string[] groups) =>
        new(new ClaimsIdentity(
            groups.Select(g => new Claim(DefaultFabAuthorizationGuard.GroupClaimType, g))));
}
