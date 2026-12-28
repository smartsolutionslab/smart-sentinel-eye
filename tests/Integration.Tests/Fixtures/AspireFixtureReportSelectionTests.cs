using Aspire.Hosting.ApplicationModel;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace SmartSentinelEye.Integration.Tests.Fixtures;

/// <summary>
/// #1918 — the startup-timeout report has to name the resource that failed.
/// Pure decision logic, so these run without Docker or the fixture.
///
/// <para>
/// The trait is how `backend` selects these (ci.yml) rather than leaving them
/// to the 30-minute `integration` job. It is a trait and not a name filter
/// because a name filter has to be extended for every new class, and the next
/// one was missed the day it was written (#2064).
/// </para>
/// </summary>
[Trait("Category", "FixtureLogic")]
public class AspireFixtureReportSelectionTests
{
    [Fact]
    public void A_service_that_exited_during_startup_is_reported()
    {
        Dictionary<string, string> states = new(StringComparer.Ordinal)
        {
            ["automation"] = "Finished",
            ["camera-catalog"] = "Running",
        };

        AspireFixture.SelectResourcesToReport(states, [with(StringComparer.Ordinal)]).ShouldBe(["automation"]);
    }

    [Fact]
    public void A_one_shot_job_that_finished_is_not_reported()
    {
        Dictionary<string, string> states = new(StringComparer.Ordinal) { ["migrations"] = "Finished" };

        AspireFixture.SelectResourcesToReport(states, [with(StringComparer.Ordinal)]).ShouldBeEmpty();
    }

    [Fact]
    public void A_one_shot_that_finished_with_a_captured_null_exit_code_is_not_reported()
    {
        // The dominant shape, not an edge case: the state capture assigns
        // `exitCodes[name] = evt.Snapshot.ExitCode` for every resource it
        // observes, so a resource with no exit code has a *present null*, not
        // an absent key. Reading that as a non-zero exit would report every
        // healthy resource and drop `migrations` from the failure section.
        Dictionary<string, string> states = new(StringComparer.Ordinal) { ["migrations"] = "Finished" };
        Dictionary<string, int?> exitCodes = new(StringComparer.Ordinal) { ["migrations"] = null };

        AspireFixture.SelectResourcesToReport(states, exitCodes).ShouldBeEmpty();
    }

    [Fact]
    public void A_resource_with_a_captured_null_exit_code_is_named_without_inventing_one()
    {
        // #1930's observation, spelled out: `automation` ends `Finished` while
        // the others reach `Running`, and its exit code was never captured.
        //
        // This assertion is inverted (spec 098). It used to require
        // `FormatLikelyCause` to stay *empty* here, and the reason it gave was
        // a wording problem, not a suppression judgement: reading the null as
        // non-zero would print "automation exited with code " — a cause line
        // with no code in it. That finding is kept, and the new sentence
        // honours it by not using the phrase at all: it says the resource
        // reached a state and that no exit code was recorded, so there is
        // never a number-shaped hole to fill.
        //
        // The selection half is unchanged — the failure section already names
        // `automation`, and a cause line must point at a section that exists.
        // The two `Running` entries are the ordinary case alongside it.
        Dictionary<string, string> states = new(StringComparer.Ordinal)
        {
            ["automation"] = "Finished",
            ["api-gateway"] = "Running",
            ["camera-catalog"] = "Running",
        };
        Dictionary<string, int?> exitCodes = new(StringComparer.Ordinal)
        {
            ["automation"] = null,
            ["api-gateway"] = null,
            ["camera-catalog"] = null,
        };

        AspireFixture.SelectResourcesToReport(states, exitCodes).ShouldBe(["automation"]);

        var cause = AspireFixture.FormatLikelyCause(states, exitCodes);

        cause.ShouldStartWith("Likely cause: ");
        cause.ShouldContain("automation");
        cause.ShouldContain("Finished");
        cause.ShouldContain("no exit code");
        cause.ShouldNotContain("exited with code");
        cause.ShouldNotContain("api-gateway");
        cause.ShouldNotContain("camera-catalog");
    }

    [Fact]
    public void A_long_running_resource_that_finished_with_exit_code_zero_is_named_as_a_cause()
    {
        // #1930's other branch — the one the issue's own analysis singles out:
        // "exit 0 → graceful stop. Nothing in the app asks for one, so look at
        // the orchestrator." Exit code 0 changes *where you look next*; it does
        // not change *what broke*. A long-running service sitting in a terminal
        // state while the boot timed out waiting for it is the cause of that
        // timeout, whatever number it exited with.
        //
        // The non-zero wording must not be reused: "a non-zero exit is a
        // failure" is a false sentence over exit code 0, and #2061's cause line
        // is the sentence readers already recognise.
        Dictionary<string, string> states = new(StringComparer.Ordinal)
        {
            ["automation"] = "Finished",
            ["api-gateway"] = "Running",
            ["camera-catalog"] = "Running",
        };
        Dictionary<string, int?> exitCodes = new(StringComparer.Ordinal)
        {
            ["automation"] = 0,
            ["api-gateway"] = null,
            ["camera-catalog"] = null,
        };

        var cause = AspireFixture.FormatLikelyCause(states, exitCodes);

        cause.ShouldStartWith("Likely cause: ");
        cause.ShouldContain("automation");
        cause.ShouldContain("Finished");
        cause.ShouldContain("exit code 0");
        cause.ShouldNotContain("a non-zero exit");
        cause.ShouldNotContain("api-gateway");
        cause.ShouldNotContain("camera-catalog");
    }

    [Fact]
    public void A_one_shot_that_succeeded_in_any_ended_state_is_not_named_as_a_cause()
    {
        // Issue #2195. `IsHealthy` used to spell the one-shot exemption for
        // `Finished` only, so a `migrations` that succeeded via `Exited` —
        // reachable, per `FatalStartupStates`' own doc — was unhealthy and
        // reached the cause line, which then had to explain in its own
        // comment why it could not call the resource "long-running": the
        // predicate never checked that, because it never recognised the
        // resource as healthy to begin with. This is the corrected property:
        // a one-shot that ended successfully, in any state `EndedStates`
        // recognises as ended, is exempt exactly as a `Finished` one always
        // was — not reported, not named.
        Dictionary<string, string> states = new(StringComparer.Ordinal)
        {
            ["migrations"] = "Exited",
            ["camera-catalog"] = "Running",
        };
        Dictionary<string, int?> exitCodes = new(StringComparer.Ordinal) { ["migrations"] = 0 };

        AspireFixture.FormatLikelyCause(states, exitCodes).ShouldBeEmpty();
        AspireFixture.SelectResourcesToReport(states, exitCodes).ShouldBeEmpty();
    }

    [Fact]
    public void A_one_shot_that_failed_in_an_ended_state_other_than_Finished_is_still_named()
    {
        // The other half of #2195's fix, guarded against over-correction:
        // widening the exemption to every ended state must not also exempt a
        // one-shot that genuinely failed there. `ExitedNonZero` still gates
        // the exemption, so this reaches `died`, not the exemption — the same
        // outcome `The_report_names_a_likely_cause_when_a_resource_exited_non_zero`
        // pins for `Finished`.
        Dictionary<string, string> states = new(StringComparer.Ordinal)
        {
            ["migrations"] = "Exited",
            ["camera-catalog"] = "Running",
        };
        Dictionary<string, int?> exitCodes = new(StringComparer.Ordinal) { ["migrations"] = 134 };

        var cause = AspireFixture.FormatLikelyCause(states, exitCodes);

        cause.ShouldContain("migrations exited with code 134");
        AspireFixture.SelectResourcesToReport(states, exitCodes).ShouldBe(["migrations"]);
    }

    [Fact]
    public void A_rebuilder_that_ended_is_not_named_as_the_likely_cause()
    {
        // `The_real_failure_is_not_buried_under_idle_rebuilders` covers
        // `NotStarted`, which is the only state `IsHealthy` exempts a rebuilder
        // in. A rebuilder that *ends* is therefore unhealthy, in an ended
        // state, and — without the clause in `FormatLikelyCause` — the first
        // sentence of the report: "automation-rebuilder reached Finished and no
        // exit code was recorded". That is #1918's failure buried under idle
        // rebuilders, arriving through the one line #2061 built to be trusted.
        //
        // The rebuilder stays in the failure section; only the sentence drops
        // it. Dropping it from the section is what #1918 argued against.
        Dictionary<string, string> states = new(StringComparer.Ordinal)
        {
            ["automation"] = "Finished",
            ["automation-rebuilder"] = "Finished",
            ["camera-catalog"] = "Running",
        };
        Dictionary<string, int?> exitCodes = new(StringComparer.Ordinal)
        {
            ["automation"] = 0,
            ["automation-rebuilder"] = null,
        };

        var cause = AspireFixture.FormatLikelyCause(states, exitCodes);

        cause.ShouldStartWith("Likely cause: ");
        cause.ShouldContain("automation reached Finished");
        cause.ShouldNotContain("-rebuilder");

        AspireFixture.SelectResourcesToReport(states, exitCodes)
            .ShouldBe(["automation", "automation-rebuilder"]);
    }

    [Fact]
    public void No_cause_is_claimed_when_only_a_rebuilder_ended()
    {
        // The damaging half: with nothing else to name, an ended rebuilder is
        // the *whole* cause line, and a report that claims a cause it does not
        // have is worse than one that claims none — which is the property
        // `FormatLikelyCause` returns `string.Empty` to keep.
        Dictionary<string, string> states = new(StringComparer.Ordinal)
        {
            ["automation-rebuilder"] = "Finished",
            ["camera-catalog"] = "Running",
        };
        Dictionary<string, int?> exitCodes = new(StringComparer.Ordinal)
        {
            ["automation-rebuilder"] = null,
        };

        AspireFixture.FormatLikelyCause(states, exitCodes).ShouldBeEmpty();
    }

    [Fact]
    public void Rebuilders_that_never_started_are_not_reported()
    {
        Dictionary<string, string> states = new(StringComparer.Ordinal)
        {
            ["api-gateway-rebuilder"] = "NotStarted",
            ["automation-rebuilder"] = "NotStarted",
        };

        AspireFixture.SelectResourcesToReport(states, [with(StringComparer.Ordinal)]).ShouldBeEmpty();
    }

    [Fact]
    public void The_real_failure_is_not_buried_under_idle_rebuilders()
    {
        // The exact shape of the run that motivated this: one service exited,
        // eleven rebuilders idle. The old predicate reported the eleven and
        // omitted the one.
        Dictionary<string, string> states = new(StringComparer.Ordinal)
        {
            ["automation"] = "Finished",
            ["migrations"] = "Finished",
            ["api-gateway"] = "Running",
            ["api-gateway-rebuilder"] = "NotStarted",
            ["automation-rebuilder"] = "NotStarted",
            ["camera-catalog-rebuilder"] = "NotStarted",
        };

        AspireFixture.SelectResourcesToReport(states, [with(StringComparer.Ordinal)]).ShouldBe(["automation"]);
    }

    [Fact]
    public void A_resource_that_failed_outright_is_still_reported()
    {
        Dictionary<string, string> states = new(StringComparer.Ordinal)
        {
            ["identity"] = "FailedToStart",
            ["keycloak"] = "Running",
        };

        AspireFixture.SelectResourcesToReport(states, [with(StringComparer.Ordinal)]).ShouldBe(["identity"]);
    }

    [Fact]
    public void An_exited_resource_reports_its_exit_code()
    {
        // `Finished` alone cannot distinguish a clean shutdown from a death.
        // The exit code is the fact that decides it, and its absence is why
        // #1918's one occurrence could not be diagnosed afterwards.
        Dictionary<string, string> states = new(StringComparer.Ordinal)
        {
            ["automation"] = "Finished",
            ["camera-catalog"] = "Running",
        };
        Dictionary<string, int?> exitCodes = new(StringComparer.Ordinal)
        {
            ["automation"] = 139,
            ["camera-catalog"] = null,
        };

        var report = AspireFixture.FormatResourceStates(states, exitCodes);

        report.ShouldContain("automation: Finished (exit code 139)");
        report.ShouldContain("camera-catalog: Running");
        report.ShouldNotContain("camera-catalog: Running (exit");
    }

    [Fact]
    public void A_one_shot_that_died_is_reported()
    {
        // Run 33623647778: the AppHost never came up, nine services were
        // `FailedToStart`, and the report named all nine and none of them was
        // the cause. `migrations` had exited 134 (SIGABRT) — printed in the
        // state list two inches above, and excluded from the failure section
        // because finishing is how a one-shot succeeds, whatever the code.
        //
        // Three of the thirty-five entries carry the assertion — `migrations`
        // (the one-shot that died), any one `FailedToStart` service, and any
        // one `-rebuilder`. The rest is the run's real scenery, kept so the
        // fixture is the shape that was actually observed.
        AspireFixture.SelectResourcesToReport(
            StatesFromTheRunThatMotivatedThis(),
            ExitCodesFromTheRunThatMotivatedThis()).ShouldContain("migrations");
    }

    [Fact]
    public void The_report_names_the_one_shot_that_exited_and_its_code()
    {
        // Run 33623647778's failed-resource section listed nine services and
        // omitted `migrations`, which had exited 134. The section whose whole
        // job is to say which resource broke did not contain the one that did.
        var report = AspireFixture.FormatFailedResourceReport(
            StatesFromTheRunThatMotivatedThis(),
            ExitCodesFromTheRunThatMotivatedThis(),
            [with(StringComparer.Ordinal)]);

        report.ShouldContain("migrations (Finished, exit code 134");
    }

    [Fact]
    public void A_resource_that_ran_and_died_is_distinguishable_from_one_that_never_launched()
    {
        var report = AspireFixture.FormatFailedResourceReport(
            StatesFromTheRunThatMotivatedThis(),
            ExitCodesFromTheRunThatMotivatedThis(),
            [with(StringComparer.Ordinal)]);

        report.ShouldContain("ran and died");
        report.ShouldContain("audit-observability (FailedToStart");
        report.ShouldContain("never reached a running state");
        report.ShouldNotContain("audit-observability (FailedToStart, exit code");
    }

    [Fact]
    public void The_report_names_a_likely_cause_when_a_resource_exited_non_zero()
    {
        var cause = AspireFixture.FormatLikelyCause(
            StatesFromTheRunThatMotivatedThis(),
            ExitCodesFromTheRunThatMotivatedThis());

        // The label as well as the facts: "migrations 134" would satisfy the
        // three assertions below and would not be a sentence naming a cause.
        cause.ShouldStartWith("Likely cause: ");
        cause.ShouldContain("migrations");
        cause.ShouldContain("exited");
        cause.ShouldContain("134");
    }

    [Fact]
    public void The_timeout_message_names_the_cause_before_it_lists_the_states()
    {
        // FR-005: the cause comes first, so the reader is not asked to scan
        // forty-five state lines before learning what broke. Ordering is a
        // property of the assembled message, and until it was assembled in one
        // place, deleting the cause line from the `throw` left every test green
        // while the line disappeared from the report a human reads.
        var message = AspireFixture.FormatTimeoutMessage(
            TimeSpan.FromMinutes(8),
            StatesFromTheRunThatMotivatedThis(),
            ExitCodesFromTheRunThatMotivatedThis(),
            "(no failed resources)",
            "(no logs captured)");

        message.ShouldContain("Likely cause:");
        message.IndexOf("Likely cause:", StringComparison.Ordinal)
            .ShouldBeLessThan(message.IndexOf("Resource states:", StringComparison.Ordinal));
    }

    [Fact]
    public void The_timeout_message_carries_every_section_of_the_report()
    {
        var message = AspireFixture.FormatTimeoutMessage(
            TimeSpan.FromMinutes(8),
            StatesFromTheRunThatMotivatedThis(),
            ExitCodesFromTheRunThatMotivatedThis(),
            "---- migrations (Finished, exit code 134 — the process ran and died) ----",
            "the last camera-catalog line");

        message.ShouldContain("did not start within 8 minutes");
        message.ShouldContain("Resource states:");
        message.ShouldContain("migrations: Finished (exit code 134)");
        message.ShouldContain("Failed-resource logs:");
        message.ShouldContain("---- migrations (Finished, exit code 134 — the process ran and died) ----");
        message.ShouldContain("Last camera-catalog logs:");
        message.ShouldContain("the last camera-catalog line");
    }

    [Fact]
    public void No_cause_is_claimed_when_the_one_shot_exited_cleanly()
    {
        // #1918's case. Finishing with 0 is how a one-shot succeeds, so there
        // is nothing to name and the report must not invent a suspect.
        Dictionary<string, int?> exitCodes = new(StringComparer.Ordinal) { ["migrations"] = 0 };

        AspireFixture.FormatLikelyCause(StatesFromTheRunThatMotivatedThis(), exitCodes).ShouldBeEmpty();
    }

    [Fact]
    public void A_resource_that_crashed_and_came_back_is_not_named_as_a_cause()
    {
        // The cause line and the failure section have to agree. A resource
        // that died and restarted inside the watch window ends the window
        // `Running` — healthy, so the failure section leaves it out — while
        // still carrying the non-zero code from the earlier observation.
        // Naming it at the top of a report that then never mentions it again
        // sends the reader looking for a section that is not there.
        Dictionary<string, string> states = new(StringComparer.Ordinal) { ["camera-catalog"] = "Running" };
        Dictionary<string, int?> exitCodes = new(StringComparer.Ordinal) { ["camera-catalog"] = 137 };

        AspireFixture.SelectResourcesToReport(states, exitCodes).ShouldBeEmpty();
        AspireFixture.FormatLikelyCause(states, exitCodes).ShouldBeEmpty();
    }

    [Fact]
    public void No_cause_is_claimed_when_no_resource_states_were_captured()
    {
        AspireFixture.FormatLikelyCause(
            [with(StringComparer.Ordinal)],
            [with(StringComparer.Ordinal)]).ShouldBeEmpty();
    }

    [Fact]
    public void Idle_rebuilders_stay_out_of_the_failed_resource_report()
    {
        var report = AspireFixture.FormatFailedResourceReport(
            StatesFromTheRunThatMotivatedThis(),
            ExitCodesFromTheRunThatMotivatedThis(),
            [with(StringComparer.Ordinal)]);

        report.ShouldNotContain("-rebuilder");
    }

    [Fact]
    public void A_running_resource_with_a_failing_health_check_shows_its_health_in_the_state_list()
    {
        Dictionary<string, string> states = new(StringComparer.Ordinal) { ["rabbitmq"] = "Running" };
        var health = HealthOf(
            "rabbitmq",
            HealthStatus.Unhealthy,
            Report("rabbitmq_check", HealthStatus.Unhealthy, "Connection refused"));

        var list = AspireFixture.FormatResourceStates(states, [with(StringComparer.Ordinal)], health);

        list.ShouldContain("rabbitmq: Running (health Unhealthy)");
        list.ShouldContain("rabbitmq_check");
        list.ShouldContain("Connection refused");
    }

    [Fact]
    public void A_healthy_running_resource_shows_its_health_and_no_report_lines()
    {
        Dictionary<string, string> states = new(StringComparer.Ordinal) { ["keycloak"] = "Running" };
        var health = HealthOf(
            "keycloak",
            HealthStatus.Healthy,
            Report("keycloak_check", HealthStatus.Healthy, "all good"));

        var list = AspireFixture.FormatResourceStates(states, [with(StringComparer.Ordinal)], health);

        list.ShouldContain("keycloak: Running (health Healthy)");
        list.ShouldNotContain("keycloak_check");
        list.ShouldNotContain("all good");
    }

    [Fact]
    public void A_resource_with_no_captured_health_renders_as_it_always_did()
    {
        Dictionary<string, string> states = new(StringComparer.Ordinal)
        {
            ["camera-catalog"] = "FailedToStart",
            ["rabbitmq"] = "Running",
        };
        var health = HealthOf(
            "rabbitmq",
            HealthStatus.Unhealthy,
            Report("rabbitmq_check", HealthStatus.Unhealthy, "Connection refused"));

        var list = AspireFixture.FormatResourceStates(states, [with(StringComparer.Ordinal)], health);

        list.ShouldContain("  camera-catalog: FailedToStart\n");
    }

    [Fact]
    public void Exit_code_and_health_share_one_parenthetical()
    {
        Dictionary<string, string> states = new(StringComparer.Ordinal) { ["automation"] = "Running" };
        Dictionary<string, int?> exitCodes = new(StringComparer.Ordinal) { ["automation"] = 137 };
        var health = HealthOf(
            "automation",
            HealthStatus.Unhealthy,
            Report("automation_check", HealthStatus.Unhealthy, "No heartbeat"));

        var list = AspireFixture.FormatResourceStates(states, exitCodes, health);

        list.ShouldContain("automation: Running (exit code 137, health Unhealthy)");
    }

    [Fact]
    public void A_health_check_that_has_not_run_is_shown_as_pending()
    {
        Dictionary<string, string> states = new(StringComparer.Ordinal) { ["identity"] = "Running" };
        var health = HealthOf(
            "identity",
            HealthStatus.Unhealthy,
            Report("identity_check", status: null, description: "waiting for the first probe"));

        var list = AspireFixture.FormatResourceStates(states, [with(StringComparer.Ordinal)], health);

        list.ShouldContain("identity_check");
        var reportLine = list.Split('\n').Single(line => line.Contains("identity_check", StringComparison.Ordinal));
        reportLine.ShouldContain("pending");
        reportLine.ShouldNotContain("Unhealthy");
    }

    [Fact]
    public void At_most_three_health_reports_are_listed_per_resource()
    {
        Dictionary<string, string> states = new(StringComparer.Ordinal) { ["rabbitmq"] = "Running" };
        var health = HealthOf(
            "rabbitmq",
            HealthStatus.Unhealthy,
            Report("check_one", HealthStatus.Unhealthy, "one"),
            Report("check_two", HealthStatus.Unhealthy, "two"),
            Report("check_three", HealthStatus.Unhealthy, "three"),
            Report("check_four", HealthStatus.Unhealthy, "four"),
            Report("check_five", HealthStatus.Unhealthy, "five"));

        var list = AspireFixture.FormatResourceStates(states, [with(StringComparer.Ordinal)], health);

        list.ShouldContain("check_one");
        list.ShouldContain("check_three");
        list.ShouldContain("(+2 more)");
        list.ShouldNotContain("check_four");
        list.ShouldNotContain("check_five");
    }

    [Fact]
    public void A_long_health_description_is_truncated()
    {
        Dictionary<string, string> states = new(StringComparer.Ordinal) { ["rabbitmq"] = "Running" };
        var health = HealthOf(
            "rabbitmq",
            HealthStatus.Unhealthy,
            Report("rabbitmq_check", HealthStatus.Unhealthy, new string('x', 2000)));

        var list = AspireFixture.FormatResourceStates(states, [with(StringComparer.Ordinal)], health);

        list.ShouldContain("rabbitmq_check");
        list.ShouldNotContain(new string('x', 201));
        list.ShouldContain("…");
    }

    [Fact]
    public void The_timeout_message_carries_each_resources_health()
    {
        Dictionary<string, string> states = new(StringComparer.Ordinal) { ["rabbitmq"] = "Running" };
        var health = HealthOf(
            "rabbitmq",
            HealthStatus.Unhealthy,
            Report("rabbitmq_check", HealthStatus.Unhealthy, "Connection refused"));

        var message = AspireFixture.FormatTimeoutMessage(
            TimeSpan.FromMinutes(8),
            states,
            [with(StringComparer.Ordinal)],
            string.Empty,
            string.Empty,
            health);

        message.ShouldContain("rabbitmq: Running (health Unhealthy)");
    }

    [Fact]
    public void A_RuntimeUnhealthy_resource_is_named_as_the_likely_cause()
    {
        var states = StatesFromTheRunThatMotivatedThis();
        states["mediamtx"] = "RuntimeUnhealthy";

        var cause = AspireFixture.FormatLikelyCause(states, [with(StringComparer.Ordinal)]);

        cause.ShouldStartWith("Likely cause: ");
        cause.ShouldContain("mediamtx");
        cause.ShouldContain("RuntimeUnhealthy");
        cause.ShouldNotContain("stream-distribution");
    }

    [Fact]
    public void A_running_resource_that_fails_its_health_check_is_named_as_the_likely_cause()
    {
        var states = WaitingServicesBehind("rabbitmq");
        var health = HealthOf(
            "rabbitmq",
            HealthStatus.Unhealthy,
            Report("rabbitmq_check", HealthStatus.Unhealthy, "Connection refused"));

        var cause = AspireFixture.FormatLikelyCause(states, [with(StringComparer.Ordinal)], health);

        cause.ShouldStartWith("Likely cause: ");
        cause.ShouldContain("rabbitmq");
        cause.ShouldContain("Unhealthy");
        cause.ShouldNotContain("camera-catalog");
        cause.ShouldNotContain("identity");
    }

    [Fact]
    public void A_health_check_that_has_not_run_is_not_named_as_a_cause()
    {
        // Arrives green: the arm does not exist yet, so nothing can over-name.
        // It guards FR-005's pending rule against Aspire's aggregate, which
        // reads Unhealthy for a check that has not run.
        var states = WaitingServicesBehind("identity-db");
        var health = HealthOf(
            "identity-db",
            HealthStatus.Unhealthy,
            Report("identity_check", status: null, description: null));

        AspireFixture.FormatLikelyCause(states, [with(StringComparer.Ordinal)], health).ShouldBeEmpty();
    }

    [Fact]
    public void A_running_resource_whose_reports_are_all_healthy_is_not_named_as_a_cause()
    {
        // Arrives green, for the same reason as the pending-report fact.
        var states = WaitingServicesBehind("rabbitmq");
        var health = HealthOf(
            "rabbitmq",
            HealthStatus.Healthy,
            Report("rabbitmq_check", HealthStatus.Healthy, "all good"));

        AspireFixture.FormatLikelyCause(states, [with(StringComparer.Ordinal)], health).ShouldBeEmpty();
    }

    [Fact]
    public void Death_is_named_before_unhealth_and_nothing_twice()
    {
        var states = WaitingServicesBehind("rabbitmq");
        states["migrations"] = "Finished";
        Dictionary<string, int?> exitCodes = new(StringComparer.Ordinal) { ["migrations"] = 134 };
        var health = HealthOf(
            "rabbitmq",
            HealthStatus.Unhealthy,
            Report("rabbitmq_check", HealthStatus.Unhealthy, "Connection refused"));

        var cause = AspireFixture.FormatLikelyCause(states, exitCodes, health);

        cause.ShouldContain("migrations");
        cause.ShouldContain("rabbitmq");
        cause.IndexOf("migrations", StringComparison.Ordinal)
            .ShouldBeLessThan(cause.IndexOf("rabbitmq", StringComparison.Ordinal));
        cause.Split("migrations").Length.ShouldBe(2);
        cause.Split("rabbitmq").Length.ShouldBe(2);
    }

    [Fact]
    public void The_unhealthy_sentence_does_not_claim_a_death()
    {
        var states = WaitingServicesBehind("rabbitmq");
        var health = HealthOf(
            "rabbitmq",
            HealthStatus.Unhealthy,
            Report("rabbitmq_check", HealthStatus.Unhealthy, "Connection refused"));

        var cause = AspireFixture.FormatLikelyCause(states, [with(StringComparer.Ordinal)], health);

        cause.ShouldContain("rabbitmq");
        cause.ShouldNotContain("exited");
        cause.ShouldNotContain("died");
    }

    [Fact]
    public void A_RuntimeUnhealthy_resource_is_not_said_to_have_a_health_report()
    {
        var states = StatesFromTheRunThatMotivatedThis();
        states["mediamtx"] = "RuntimeUnhealthy";

        var cause = AspireFixture.FormatLikelyCause(states, [with(StringComparer.Ordinal)]);

        cause.Contains("with health Unhealthy", StringComparison.Ordinal).ShouldBeFalse();
        cause.ShouldContain("container runtime");
        cause.ShouldNotContain("exited");
        cause.ShouldNotContain("died");
    }

    [Fact]
    public void A_Running_resource_with_an_Unhealthy_report_is_said_to_have_that_health()
    {
        var states = WaitingServicesBehind("rabbitmq");
        var health = HealthOf(
            "rabbitmq",
            HealthStatus.Unhealthy,
            Report("rabbitmq_check", HealthStatus.Unhealthy, "Connection refused"));

        var cause = AspireFixture.FormatLikelyCause(states, [with(StringComparer.Ordinal)], health);

        cause.Contains("rabbitmq was Running with health Unhealthy", StringComparison.Ordinal).ShouldBeTrue();
    }

    [Fact]
    public void Many_RuntimeUnhealthy_resources_are_named_in_a_bounded_sentence()
    {
        Dictionary<string, string> states = [with(StringComparer.Ordinal)];
        for (var index = 10; index < 50; index++)
        {
            states[$"svc-{index}"] = "RuntimeUnhealthy";
        }

        var cause = AspireFixture.FormatLikelyCause(states, [with(StringComparer.Ordinal)]);

        cause.ShouldContain("svc-10");
        cause.ShouldContain("+37 more");
        cause.ShouldNotContain("svc-49");
        cause.Length.ShouldBeLessThan(500);
    }

    [Fact]
    public void Many_Running_resources_with_Unhealthy_reports_are_named_in_a_bounded_sentence()
    {
        Dictionary<string, string> states = [with(StringComparer.Ordinal)];
        Dictionary<string, ResourceHealth> health = [with(StringComparer.Ordinal)];
        for (var index = 10; index < 50; index++)
        {
            states[$"svc-{index}"] = "Running";
            health[$"svc-{index}"] = new ResourceHealth(
                HealthStatus.Unhealthy,
                [Report("check", HealthStatus.Unhealthy, "down")]);
        }

        var cause = AspireFixture.FormatLikelyCause(states, [with(StringComparer.Ordinal)], health);

        cause.ShouldContain("svc-10");
        cause.ShouldContain("+37 more");
        cause.ShouldNotContain("svc-49");
        cause.Length.ShouldBeLessThan(500);
    }

    [Fact]
    public void A_RuntimeUnhealthy_resource_that_exited_non_zero_is_named_exactly_once()
    {
        Dictionary<string, string> states = new(StringComparer.Ordinal) { ["mediamtx"] = "RuntimeUnhealthy" };
        Dictionary<string, int?> exitCodes = new(StringComparer.Ordinal) { ["mediamtx"] = 1 };

        var cause = AspireFixture.FormatLikelyCause(states, exitCodes);

        cause.ShouldContain("mediamtx exited with code 1");
        cause.Split("mediamtx").Length.ShouldBe(2);
    }

    [Fact]
    public void A_rebuilder_in_RuntimeUnhealthy_is_not_named_as_a_cause()
    {
        Dictionary<string, string> states = new(StringComparer.Ordinal) { ["automation-rebuilder"] = "RuntimeUnhealthy" };

        AspireFixture.FormatLikelyCause(states, [with(StringComparer.Ordinal)]).ShouldBeEmpty();
    }

    [Fact]
    public void A_Running_rebuilder_with_an_Unhealthy_report_is_not_named_as_a_cause()
    {
        Dictionary<string, string> states = new(StringComparer.Ordinal) { ["automation-rebuilder"] = "Running" };
        var health = HealthOf(
            "automation-rebuilder",
            HealthStatus.Unhealthy,
            Report("automation_check", HealthStatus.Unhealthy, "down"));

        AspireFixture.FormatLikelyCause(states, [with(StringComparer.Ordinal)], health).ShouldBeEmpty();
    }

    [Fact]
    public void A_Running_resource_whose_only_non_healthy_report_is_Degraded_is_not_named_as_a_cause()
    {
        var states = WaitingServicesBehind("rabbitmq");
        var health = HealthOf(
            "rabbitmq",
            HealthStatus.Degraded,
            Report("rabbitmq_check", HealthStatus.Degraded, "slow"));

        AspireFixture.FormatLikelyCause(states, [with(StringComparer.Ordinal)], health).ShouldBeEmpty();
    }

    [Fact]
    public void Only_the_first_line_of_an_exception_text_is_printed()
    {
        Dictionary<string, string> states = new(StringComparer.Ordinal) { ["rabbitmq"] = "Running" };
        var health = HealthOf(
            "rabbitmq",
            HealthStatus.Unhealthy,
            new HealthReportSnapshot("rabbitmq_check", HealthStatus.Unhealthy, null, "Boom\n   at X.Y()"));

        var list = AspireFixture.FormatResourceStates(states, [with(StringComparer.Ordinal)], health);

        list.Split('\n').Single(line => line.Contains("rabbitmq_check", StringComparison.Ordinal)).ShouldEndWith("Boom");
        list.ShouldNotContain("at X.Y");
    }

    [Fact]
    public void Only_the_first_line_of_a_description_is_printed()
    {
        Dictionary<string, string> states = new(StringComparer.Ordinal) { ["rabbitmq"] = "Running" };
        var health = HealthOf(
            "rabbitmq",
            HealthStatus.Unhealthy,
            Report("rabbitmq_check", HealthStatus.Unhealthy, "Connection refused\nUNINDENTED-INJECTED-LINE"));

        var list = AspireFixture.FormatResourceStates(states, [with(StringComparer.Ordinal)], health);

        list.ShouldContain("Connection refused");
        list.ShouldNotContain("UNINDENTED-INJECTED-LINE");
    }

    [Fact]
    public void An_empty_description_is_absent_so_the_exception_text_still_shows()
    {
        Dictionary<string, string> states = new(StringComparer.Ordinal) { ["rabbitmq"] = "Running" };
        var health = HealthOf(
            "rabbitmq",
            HealthStatus.Unhealthy,
            new HealthReportSnapshot("rabbitmq_check", HealthStatus.Unhealthy, string.Empty, "Boom"));

        var list = AspireFixture.FormatResourceStates(states, [with(StringComparer.Ordinal)], health);

        list.Split('\n').Single(line => line.Contains("rabbitmq_check", StringComparison.Ordinal)).ShouldEndWith("Boom");
    }

    [Fact]
    public void A_truncated_description_prints_at_most_200_characters_including_the_ellipsis()
    {
        Dictionary<string, string> states = new(StringComparer.Ordinal) { ["rabbitmq"] = "Running" };
        var health = HealthOf(
            "rabbitmq",
            HealthStatus.Unhealthy,
            Report("rabbitmq_check", HealthStatus.Unhealthy, new string('x', 2000)));

        var list = AspireFixture.FormatResourceStates(states, [with(StringComparer.Ordinal)], health);

        var line = list.Split('\n').Single(candidate => candidate.Contains("rabbitmq_check", StringComparison.Ordinal));
        var printed = line[(line.IndexOf(" - ", StringComparison.Ordinal) + 3)..];
        printed.Length.ShouldBe(200);
        printed.ShouldEndWith("…");
    }

    private static HealthReportSnapshot Report(string name, HealthStatus? status, string? description) =>
        new(name, status, description, null);

    private static Dictionary<string, ResourceHealth> HealthOf(
        string resource,
        HealthStatus? aggregate,
        params HealthReportSnapshot[] reports) =>
        new(StringComparer.Ordinal) { [resource] = new ResourceHealth(aggregate, [.. reports]) };

    private static Dictionary<string, string> WaitingServicesBehind(string dependency) =>
        new(StringComparer.Ordinal)
        {
            [dependency] = "Running",
            ["audit-observability"] = "Waiting",
            ["automation"] = "Waiting",
            ["camera-catalog"] = "Waiting",
            ["event-ingestion"] = "Waiting",
            ["identity"] = "Waiting",
            ["layout-composition"] = "Waiting",
            ["overlay-designer"] = "Waiting",
            ["stream-distribution"] = "Waiting",
            ["system-variables"] = "Waiting",
        };

    private static Dictionary<string, string> StatesFromTheRunThatMotivatedThis() =>
        new(StringComparer.Ordinal)
        {
            ["audit-observability"] = "FailedToStart",
            ["automation"] = "FailedToStart",
            ["camera-catalog"] = "FailedToStart",
            ["event-ingestion"] = "FailedToStart",
            ["identity"] = "FailedToStart",
            ["layout-composition"] = "FailedToStart",
            ["overlay-designer"] = "FailedToStart",
            ["stream-distribution"] = "FailedToStart",
            ["system-variables"] = "FailedToStart",

            ["migrations"] = "Finished",

            ["api-gateway-rebuilder"] = "NotStarted",
            ["audit-observability-rebuilder"] = "NotStarted",
            ["automation-rebuilder"] = "NotStarted",
            ["camera-catalog-rebuilder"] = "NotStarted",
            ["event-ingestion-rebuilder"] = "NotStarted",
            ["identity-rebuilder"] = "NotStarted",
            ["layout-composition-rebuilder"] = "NotStarted",
            ["migrations-rebuilder"] = "NotStarted",
            ["overlay-designer-rebuilder"] = "NotStarted",
            ["stream-distribution-rebuilder"] = "NotStarted",
            ["system-variables-rebuilder"] = "NotStarted",

            ["api-gateway"] = "Running",
            ["audit-db"] = "Running",
            ["automation-db"] = "Running",
            ["camera-catalog-db"] = "Running",
            ["event-ingestion-db"] = "Running",
            ["fixture-video"] = "Running",
            ["identity-db"] = "Running",
            ["keycloak"] = "Running",
            ["layout-composition-db"] = "Running",
            ["mediamtx"] = "Running",
            ["overlay-designer-db"] = "Running",
            ["postgres"] = "Running",
            ["rabbitmq"] = "Running",
            ["stream-distribution-db"] = "Running",
            ["system-variables-db"] = "Running",
        };

    private static Dictionary<string, int?> ExitCodesFromTheRunThatMotivatedThis() =>
        new(StringComparer.Ordinal) { ["migrations"] = 134 };
}
