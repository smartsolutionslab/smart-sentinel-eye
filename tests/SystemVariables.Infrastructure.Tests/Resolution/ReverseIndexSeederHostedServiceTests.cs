using System.Net;
using System.Text;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SmartSentinelEye.SystemVariables.Infrastructure.Resolution;
using SmartSentinelEye.SystemVariables.Infrastructure.Tests.Fakes;

namespace SmartSentinelEye.SystemVariables.Infrastructure.Tests.Resolution;

/// <summary>
/// Spec 126 (#2158) — the seeder's refusal semantics, driven through a
/// hand-written <see cref="HttpMessageHandler"/> stub (ADR-0054: no mocking
/// framework at the transport seam).
///
/// <para>
/// <b>Why the log is the assertion.</b> A refused seed and a successful one
/// differ in nothing the seeder returns — <c>StartAsync</c> completes either
/// way (FR-006), and the index is simply left as it was. The only surviving
/// difference is what was written to the log, so the level and the words are
/// the behaviour under test rather than a convenience.
/// </para>
///
/// <para>
/// <b>The discriminator is deliberate.</b> Raising every non-success status to
/// <c>Error</c> would satisfy the two refusal facts below and be wrong:
/// FR-005 keeps an overlay-designer outage at <c>Warning</c>, because that one
/// genuinely does self-heal from <c>OverlayRevisionPublishedV3</c> events. The
/// 503 fact is green before this change and must stay green after it.
/// </para>
/// </summary>
public class ReverseIndexSeederHostedServiceTests
{
    private const string OverlayDesignerClientName = "overlay-designer";
    private const string LabelText = "OEE {{oeeLine1}}";
    private const string SecondLabelText = "Status: {{status}}";

    private static readonly Guid Overlay = Guid.CreateVersion7();

    // Spec 300 (#2349), ADR-0165: the revision's set is "elements", not
    // "labels" — each a kind + colour. Two Text elements here so the
    // fixture also proves the seeder reads every one of them, not just the
    // first.
    private static readonly string PublishedListing = $$"""
        {
          "chains": [],
          "published": [
            {
              "overlayIdentifier": "{{Overlay}}",
              "name": "Line 1 OEE",
              "revisionNumber": 3,
              "publication": 5,
              "elements": [
                { "kind": "Text", "color": "#FFFFFFD9", "text": "{{LabelText}}" },
                { "kind": "Text", "color": "#FFFFFFD9", "text": "{{SecondLabelText}}" }
              ],
              "publishedAt": "2026-09-10T08:00:00Z"
            }
          ]
        }
        """;

    [Fact]
    public async Task The_seed_records_the_listed_publication_so_an_older_archive_does_not_remove_the_overlay()
    {
        InMemoryReverseIndex index = new();
        var harness = SeederHarness.Create(new(ScriptedOverlayDesigner.Respond(HttpStatusCode.OK, PublishedListing)), index);
        await harness.StartAsync();
        await SeederHarness.WaitForFirstLogAsync(harness.Logger);
        await harness.StopAsync();

        index.TryRemoveOverlay(Overlay, 4).ShouldBeFalse();
        index.LookupLabelTexts(Overlay).ShouldNotBeNull();
    }

    // ---- a refusal (FR-004) ----

    /// <summary>
    /// A 401 that reaches the seeder has already survived the standard
    /// resilience handler's retries (ADR-0143 retries <c>GET</c>), so it is not
    /// a blip: the credential is wrong, missing or disabled. That is an
    /// operator-actionable misconfiguration, and a <c>Warning</c> among the
    /// startup noise is how it went unnoticed from spec 005 to #2158.
    /// </summary>
    [Fact]
    public async Task A_refused_seed_is_logged_as_an_error()
    {
        var seed = await RunAsync(HttpStatusCode.Unauthorized);

        seed.Logger.Entries.Count.ShouldBe(1, Transcript(seed));
        seed.Logger.Entries[0].Level.ShouldBe(
            LogLevel.Error,
            "a 401 means the seeder's credential was refused; still Error, though it is now retried. "
            + Transcript(seed));
        AssertNamesAttemptAndDelayButNoFalsePromise(seed.Logger.Entries[0].Message, 1, "00:00:02");
    }

    /// <summary>
    /// A 403 is the same defect wearing a different status — the client
    /// authenticated but holds no <c>sse.overlays.read</c> — and takes the same
    /// branch. Separated from the 401 fact because an implementation that
    /// branched on <c>Unauthorized</c> alone would pass that one.
    /// </summary>
    [Fact]
    public async Task A_forbidden_seed_is_logged_as_an_error()
    {
        var seed = await RunAsync(HttpStatusCode.Forbidden);

        seed.Logger.Entries.Count.ShouldBe(1, Transcript(seed));
        seed.Logger.Entries[0].Level.ShouldBe(
            LogLevel.Error,
            "a 403 means the token carries no sse.overlays.read; still Error, though it is now retried. "
            + Transcript(seed));
        AssertNamesAttemptAndDelayButNoFalsePromise(seed.Logger.Entries[0].Message, 1, "00:00:02");
    }

    /// <summary>
    /// The message that ships today ends "The index will populate as new
    /// OverlayRevisionPublishedV3 events arrive." That sentence is true of an
    /// overlay-designer outage and false of a rejected credential: no event
    /// republishes the overlays that were already published before the process
    /// started, so the index stays empty for the life of the host. A message
    /// that is confidently wrong is worse than no message.
    ///
    /// <para>
    /// The two banned phrases are the affirmative promises the two existing
    /// swallow messages make ("will populate", "will kick in"). Only the
    /// affirmative forms are banned, so a replacement is free to say the
    /// opposite — "the index will not populate until the credential is fixed"
    /// reads as it should and passes.
    /// </para>
    /// </summary>
    [Fact]
    public async Task A_refused_seed_does_not_promise_a_self_heal()
    {
        var seed = await RunAsync(HttpStatusCode.Unauthorized);

        var message = seed.Logger.Entries.Single().Message;

        message.Contains("will populate", StringComparison.OrdinalIgnoreCase).ShouldBeFalse(
            $"a refused credential does not self-heal, but the message promises it does: '{message}'");
        message.Contains("will kick in", StringComparison.OrdinalIgnoreCase).ShouldBeFalse(
            $"a refused credential does not self-heal, but the message promises it does: '{message}'");
    }

    // ---- everything else keeps the warning (FR-005) ----

    /// <summary>
    /// The discriminator. An overlay-designer that is down or broken genuinely
    /// does self-heal — it will republish, and those events refill the index —
    /// so FR-005 leaves this at <c>Warning</c> with the message it already has.
    /// Green before spec 126 and green after; an implementation that lifted
    /// every non-success status to <c>Error</c> fails here and nowhere else.
    /// </summary>
    [Fact]
    public async Task A_server_error_stays_a_warning()
    {
        var seed = await RunAsync(HttpStatusCode.ServiceUnavailable);

        seed.Logger.Entries.Count.ShouldBe(1, Transcript(seed));
        seed.Logger.Entries[0].Level.ShouldBe(
            LogLevel.Warning,
            "a 503 is an overlay-designer outage, which the retry loop repairs. "
            + Transcript(seed));
        AssertNamesAttemptAndDelayButNoFalsePromise(seed.Logger.Entries[0].Message, 1, "00:00:02");
    }

    // ---- the host still starts (FR-006) ----

    /// <summary>
    /// The trade spec 126 declines to make. Throwing from
    /// <c>IHostedService.StartAsync</c> would swap a degraded reverse index for
    /// a total SystemVariables outage — no variable reads, no writes, no API.
    /// The sibling precedent, StreamDistribution's attribution pass (removed by
    /// spec 423), settled this the same way.
    /// </summary>
    [Fact]
    public async Task A_refused_seed_leaves_the_host_started()
    {
        // No throw: StartAsync completing is the host starting.
        var seed = await RunAsync(HttpStatusCode.Unauthorized);

        seed.Index.AllOverlays().ShouldBeEmpty("a refusal leaves the index as it was; it does not fail");
    }

    // ---- the parse, unchanged ----

    /// <summary>
    /// The green companion. Spec 126 changes the credential and one log branch
    /// and nothing else; this is what keeps the parse of the listing — and the
    /// success path through it — from moving underneath the change.
    /// </summary>
    [Fact]
    public async Task A_successful_seed_populates_the_index()
    {
        var seed = await RunAsync(HttpStatusCode.OK, PublishedListing);

        seed.Index.LookupOverlays("oeeLine1").ShouldBe([Overlay]);
        seed.Index.LookupOverlays("status").ShouldBe([Overlay]);
        var texts = seed.Index.LookupLabelTexts(Overlay);
        texts!.Count.ShouldBe(2);
        texts[0].ShouldBe(LabelText);
        texts[1].ShouldBe(SecondLabelText);
    }

    /// <summary>
    /// Spec 150 (#2345) T014, re-verified by spec 300 (#2349) — the
    /// silent-break this re-verification guards. A revision's GET payload
    /// carries its set under <c>"elements"</c>, not <c>"labels"</c> (spec
    /// 300 renamed the field again on top of spec 150's text → labels cut).
    /// Reading the old property name compiles cleanly and throws nothing;
    /// it just seeds zero overlays on every cold start, so every
    /// placeholder on every wall silently stops resolving the next time
    /// SystemVariables restarts — the exact class of bug spec 150 shipped
    /// once already. Proved by counterfactual below
    /// (<see cref="Against_the_unchanged_labels_reading_seeder_this_payload_seeds_zero"/>).
    /// </summary>
    [Fact]
    public async Task A_published_listing_in_the_new_shape_seeds_every_element_of_every_overlay()
    {
        var seed = await RunAsync(HttpStatusCode.OK, PublishedListing);

        seed.Logger.Entries.ShouldContain(
            entry => entry.Message.Contains("seeded with 1 published overlays", StringComparison.Ordinal),
            Transcript(seed));
        seed.Index.AllOverlays().ShouldBe([Overlay]);
    }

    /// <summary>
    /// Spec 300 (#2349), ADR-0165, T014 — a <c>Box</c> element (no
    /// <c>"text"</c> at all, unlike every element before this spec) at
    /// ordinal 0 must not shift the <c>Text</c> element at ordinal 1 onto
    /// the wrong index. <c>IReverseIndex.LookupLabelTexts</c>'s own
    /// cached list stays index-aligned with the element array by contract —
    /// unchanged by spec 301 (#2720) — so the seeder fills the Box's slot
    /// with <see cref="string.Empty"/> rather than skipping it.
    /// <c>ResolvedTextPairs</c> (spec 301 US2) is what later drops that
    /// empty entry and keys the rest by template; this test is about the
    /// reverse index's own cache shape, one layer below that.
    /// </summary>
    [Fact]
    public async Task A_box_then_text_payload_seeds_an_empty_string_then_the_text()
    {
        var listing = BoxThenTextListing();

        var seed = await RunAsync(HttpStatusCode.OK, listing);

        var texts = seed.Index.LookupLabelTexts(Overlay);
        texts!.Count.ShouldBe(2, "the Box must still occupy its own slot.");
        texts[0].ShouldBe(string.Empty, "a Box has no \"text\"; it contributes an empty string, not a shift.");
        texts[1].ShouldBe(LabelText, "the Text element must stay at index 1, not slide to index 0.");
    }

    /// <summary>
    /// The counterfactual for both facts above, run against the pre-spec-300
    /// parsing that reads <c>"labels"</c> instead of <c>"elements"</c> —
    /// inlined here rather than exercised through the real seeder, since the
    /// production code no longer contains that branch. This is the proof
    /// that the red test above is red for the right reason: a seeder that
    /// still reads <c>"labels"</c> finds no such property on this payload
    /// and silently seeds <b>zero</b> overlays, which is exactly the outage
    /// T014 guards against.
    /// </summary>
    [Fact]
    public void Against_the_unchanged_labels_reading_seeder_this_payload_seeds_zero()
    {
        using var document = System.Text.Json.JsonDocument.Parse(BoxThenTextListing());
        var overlay = document.RootElement.GetProperty("published")[0];

        var unchangedSeederWouldSeedThisOverlay =
            overlay.TryGetProperty("labels", out var labelsElement)
            && labelsElement.ValueKind == System.Text.Json.JsonValueKind.Array;

        unchangedSeederWouldSeedThisOverlay.ShouldBeFalse(
            "the unchanged seeder reads \"labels\", which this \"elements\"-shaped payload does not have — "
            + "it would seed zero overlays from this exact payload.");
    }

    private static string BoxThenTextListing() => $$"""
        {
          "chains": [],
          "published": [
            {
              "overlayIdentifier": "{{Overlay}}",
              "name": "Line 1 OEE",
              "revisionNumber": 1,
              "elements": [
                { "kind": "Box", "color": "#D32F2F00" },
                { "kind": "Text", "color": "#FFFFFFD9", "text": "{{LabelText}}" }
              ],
              "publishedAt": "2026-09-10T08:00:00Z"
            }
          ]
        }
        """;

    // ---- the credential itself ----

    /// <summary>
    /// The defect, stated as narrowly as it can honestly be stated here.
    ///
    /// <para>
    /// The bearer spec 126 adds arrives through a delegating handler on the
    /// named <c>overlay-designer</c> client, which is DI wiring this test does
    /// not build — the stub client handed back by the factory has no such
    /// handler, so this fact is green before the change and green after it.
    /// <b>The wiring test is the integration one</b>,
    /// <c>Integration.Tests/SystemVariables/ReverseIndexSeedCredentialTests</c>,
    /// which mints the real service account against the real Keycloak.
    /// </para>
    ///
    /// <para>
    /// What it does pin is the seam: the seeder asks the factory for
    /// <c>overlay-designer</c> and sets no header of its own, so the credential
    /// has to come from that client's pipeline. An implementation that instead
    /// injected a token provider into the seeder — changing the constructor the
    /// plan says stays — would fail here.
    /// </para>
    /// </summary>
    [Fact]
    public async Task The_seed_request_today_carries_no_authorization_header()
    {
        var seed = await RunAsync(HttpStatusCode.OK, PublishedListing);

        seed.Factory.RequestedNames.ShouldBe([OverlayDesignerClientName]);
        seed.Transport.Authorization.ShouldBeNull(
            "the seeder sets no Authorization header itself; the bearer must come from the "
            + "named client's handler pipeline");
    }

    // ---- a refused token mint (#2158, found at phase 5) ----

    /// <summary>
    /// The refusal a broken deployment actually produces. The bearer is minted
    /// by <c>ClientCredentialsTokenProvider</c> inside the named client's
    /// handler pipeline, so a missing, disabled or wrong-secret
    /// <c>system-variables-seeder</c> is refused by <b>Keycloak</b>, not by
    /// overlay-designer: the mint's <c>EnsureSuccessStatusCode()</c> throws an
    /// <see cref="HttpRequestException"/> carrying the 401, which surfaces out
    /// of the seeder's <c>GetAsync</c> as an exception rather than as a
    /// response.
    ///
    /// <para>
    /// So the status branch of FR-004 never runs, and the most likely
    /// misconfiguration of all takes the catch-all instead — <c>SeedFailed</c>
    /// at <c>Warning</c>, promising a repair that cannot happen. Same defect,
    /// different door. Observed on the dev stack at phase 5, against a Keycloak
    /// that did not yet hold the client.
    /// </para>
    /// </summary>
    [Fact]
    public async Task A_refused_token_mint_is_logged_as_an_error()
    {
        var seed = await RunThrowingAsync(RefusedMint());

        seed.Logger.Entries.Count.ShouldBe(1, FailureTranscript(seed));
        seed.Logger.Entries[0].Level.ShouldBe(
            LogLevel.Error,
            "a 401 thrown out of the token mint is the same refused credential as a 401 "
            + "response: still Error, though it is now retried. " + FailureTranscript(seed));
        AssertNamesAttemptAndDelayButNoFalsePromise(seed.Logger.Entries[0].Message, 1, "00:00:02");
    }

    /// <summary>
    /// The words, for the same reason as
    /// <see cref="A_refused_seed_does_not_promise_a_self_heal"/>: nothing
    /// republishes an overlay that was already published, so the index stays
    /// empty for the life of the host. Today this path says "Self-heal will
    /// kick in as overlay V1 events arrive", which is a promise the process
    /// cannot keep.
    ///
    /// <para>
    /// Only the affirmative promises are banned, so a replacement is free to
    /// say the opposite.
    /// </para>
    /// </summary>
    [Fact]
    public async Task A_refused_token_mint_does_not_promise_a_self_heal()
    {
        var seed = await RunThrowingAsync(RefusedMint());

        var message = seed.Logger.Entries.Single().Message;

        message.Contains("will populate", StringComparison.OrdinalIgnoreCase).ShouldBeFalse(
            $"a refused mint does not self-heal, but the message promises it does: '{message}'");
        message.Contains("will kick in", StringComparison.OrdinalIgnoreCase).ShouldBeFalse(
            $"a refused mint does not self-heal, but the message promises it does: '{message}'");
    }

    /// <summary>
    /// The discriminator for the throwing path, and the reason the fix cannot
    /// be "lift the catch-all to <c>Error</c>". A transport failure carrying no
    /// status — overlay-designer unreachable, DNS not up yet, connection
    /// refused during a rolling start — is the outage case FR-005 keeps at
    /// <c>Warning</c>, and it genuinely does self-heal from
    /// <c>OverlayRevisionPublishedV3</c> events.
    ///
    /// <para>
    /// Green before this change and green after it. An implementation that
    /// discriminates on the exception's <c>StatusCode</c> passes this and the
    /// two facts above; one that raises every caught exception fails here and
    /// nowhere else.
    /// </para>
    /// </summary>
    [Fact]
    public async Task A_transport_failure_that_is_not_a_refusal_stays_a_warning()
    {
        HttpRequestException unreachable = new("overlay-designer unreachable");

        var seed = await RunThrowingAsync(unreachable);

        seed.Logger.Entries.Count.ShouldBe(1, FailureTranscript(seed));
        seed.Logger.Entries[0].Level.ShouldBe(
            LogLevel.Warning,
            "an unreachable overlay-designer is an outage, which the retry loop repairs. "
            + FailureTranscript(seed));
        AssertNamesAttemptAndDelayButNoFalsePromise(seed.Logger.Entries[0].Message, 1, "00:00:02");
        seed.Logger.Entries[0].Exception.ShouldBeSameAs(
            unreachable, "the outage branch still carries the cause. " + FailureTranscript(seed));
        seed.Logger.Entries[0].Message.Contains("refused", StringComparison.OrdinalIgnoreCase)
            .ShouldBeFalse(
                "an outage is not a refused credential and must not be reported as one. "
                + FailureTranscript(seed));
    }

    /// <summary>
    /// FR-006 for the throwing path.
    /// <see cref="A_refused_seed_leaves_the_host_started"/> covers a 401
    /// <i>response</i>; a 401 that arrives as an exception is a different
    /// branch, and the trade ADR-0116 settled is the same one — a degraded
    /// index beats no SystemVariables at all. Green today, and it is what keeps
    /// "make the refusal loud" from becoming "make the refusal fatal".
    /// </summary>
    [Fact]
    public async Task A_refused_token_mint_leaves_the_host_started()
    {
        // No throw: StartAsync completing is the host starting.
        var seed = await RunThrowingAsync(RefusedMint());

        seed.Index.AllOverlays().ShouldBeEmpty(
            "a refused mint leaves the index as it was; it does not fail");
    }

    // ---- spec 465 (#3182): a seed that fails is retried (FR-001, FR-002, FR-004, FR-008) ----
    //
    // Driven through the clock: the loop waits with Task.Delay(delay, timeProvider, ct),
    // so a test advances a ManualTimeProvider and never sleeps. Real waits below are
    // only for the background loop to reach its next await.

    private static readonly Guid FirstOverlay = Guid.CreateVersion7();
    private static readonly Guid SecondOverlay = Guid.CreateVersion7();

    private static readonly TimeSpan[] ExpectedBackoff =
    [
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(4),
        TimeSpan.FromSeconds(8),
        TimeSpan.FromSeconds(16),
        TimeSpan.FromSeconds(30),
        TimeSpan.FromSeconds(30),
    ];

    private static string TwoOverlayListing() =>
        Listing((FirstOverlay, "A {{alpha}}"), (SecondOverlay, "B {{beta}}"));

    private static string Listing(params (Guid Identifier, string Text)[] overlays) =>
        "{ \"published\": ["
        + string.Join(
            ",",
            overlays.Select(overlay =>
                "{ \"overlayIdentifier\": \"" + overlay.Identifier + "\", \"elements\": "
                + "[ { \"kind\": \"Text\", \"text\": \"" + overlay.Text + "\" } ] }"))
        + "] }";

    [Fact]
    public async Task A_seed_that_times_out_is_retried_and_the_index_is_populated()
    {
        await AssertRecoversOnSecondAttemptAsync(
            ScriptedOverlayDesigner.Throw(new TimeoutException("The operation didn't complete within the allowed timeout.")));
    }

    [Fact]
    public async Task A_service_unavailable_seed_is_retried_and_the_index_is_populated()
    {
        await AssertRecoversOnSecondAttemptAsync(
            ScriptedOverlayDesigner.Respond(HttpStatusCode.ServiceUnavailable));
    }

    [Fact]
    public async Task A_transport_failure_seed_is_retried_and_the_index_is_populated()
    {
        await AssertRecoversOnSecondAttemptAsync(
            ScriptedOverlayDesigner.Throw(new HttpRequestException("overlay-designer unreachable")));
    }

    [Fact]
    public async Task A_listing_without_the_published_key_is_retried_and_the_index_is_populated()
    {
        await AssertRecoversOnSecondAttemptAsync(
            ScriptedOverlayDesigner.Respond(HttpStatusCode.OK, """{ "chains": [] }"""));
    }

    [Fact]
    public async Task An_unauthorized_seed_is_retried_and_the_index_is_populated()
    {
        await AssertRecoversOnSecondAttemptAsync(
            ScriptedOverlayDesigner.Respond(HttpStatusCode.Unauthorized));
    }

    [Fact]
    public async Task A_forbidden_seed_is_retried_and_the_index_is_populated()
    {
        await AssertRecoversOnSecondAttemptAsync(
            ScriptedOverlayDesigner.Respond(HttpStatusCode.Forbidden));
    }

    [Fact]
    public async Task A_refused_token_mint_is_retried_and_the_index_is_populated()
    {
        await AssertRecoversOnSecondAttemptAsync(ScriptedOverlayDesigner.Throw(RefusedMint()));
    }

    [Fact]
    public async Task A_seed_that_succeeds_on_the_third_attempt_makes_exactly_three_requests()
    {
        ScriptedOverlayDesigner transport = new(
            ScriptedOverlayDesigner.Respond(HttpStatusCode.ServiceUnavailable),
            ScriptedOverlayDesigner.Respond(HttpStatusCode.ServiceUnavailable),
            ScriptedOverlayDesigner.Respond(HttpStatusCode.OK, TwoOverlayListing()));
        var harness = SeederHarness.Create(transport);
        await harness.StartAsync();

        (await harness.WaitForDelayAsync()).ShouldBeTrue(harness.Transcript());
        harness.Clock.Advance(TimeSpan.FromSeconds(2));
        (await harness.WaitForRequestsAsync(2)).ShouldBeTrue(harness.Transcript());
        (await harness.WaitForDelayAsync()).ShouldBeTrue(harness.Transcript());
        harness.Clock.Advance(TimeSpan.FromSeconds(4));
        (await harness.WaitForLogAsync(m => m.Contains("seeded with 2", StringComparison.Ordinal)))
            .ShouldBeTrue(harness.Transcript());

        harness.Clock.Advance(TimeSpan.FromHours(1));
        await Task.Delay(100);
        await harness.StopAsync();

        transport.RequestCount.ShouldBe(3, "retries stop at the first success. " + harness.Transcript());
        harness.Clock.PendingTimerCount.ShouldBe(0, "no further delay is scheduled after a success");
    }

    [Fact]
    public async Task A_first_attempt_that_succeeds_makes_exactly_one_request_and_logs_the_count_word_for_word()
    {
        ScriptedOverlayDesigner transport = new(
            ScriptedOverlayDesigner.Respond(HttpStatusCode.OK, TwoOverlayListing()));
        var harness = SeederHarness.Create(transport);
        await harness.StartAsync();

        (await harness.WaitForLogAsync(m => m.Contains("seeded with 2", StringComparison.Ordinal)))
            .ShouldBeTrue(harness.Transcript());
        harness.Clock.Advance(TimeSpan.FromHours(1));
        await Task.Delay(100);
        await harness.StopAsync();

        transport.RequestCount.ShouldBe(1, harness.Transcript());
        var entry = harness.Logger.Entries.ShouldHaveSingleItem(harness.Transcript());
        entry.Level.ShouldBe(LogLevel.Information);
        entry.Message.ShouldBe("ReverseIndex seeded with 2 published overlays.");
    }

    [Fact]
    public async Task The_delay_between_attempts_doubles_from_two_seconds_and_is_capped_at_thirty()
    {
        ScriptedOverlayDesigner transport = new(
            ScriptedOverlayDesigner.Respond(HttpStatusCode.ServiceUnavailable));
        var harness = SeederHarness.Create(transport);
        await harness.StartAsync();

        for (var attempt = 0; attempt < ExpectedBackoff.Length; attempt++)
        {
            var delay = ExpectedBackoff[attempt];
            (await harness.WaitForRequestsAsync(attempt + 1)).ShouldBeTrue(harness.Transcript());
            (await harness.WaitForDelayAsync()).ShouldBeTrue(
                $"after attempt {attempt + 1} a delay of {delay} is awaited. " + harness.Transcript());

            harness.Clock.Advance(delay - TimeSpan.FromMilliseconds(1));
            await Task.Delay(50);
            transport.RequestCount.ShouldBe(
                attempt + 1,
                $"{delay} has not yet elapsed, so no further request may be made. " + harness.Transcript());

            harness.Clock.Advance(TimeSpan.FromMilliseconds(1));
            (await harness.WaitForRequestsAsync(attempt + 2)).ShouldBeTrue(
                $"the request follows once {delay} has elapsed. " + harness.Transcript());
        }

        await harness.StopAsync();
    }

    [Fact]
    public async Task A_seed_that_failed_twice_then_succeeded_logs_the_seeded_line_once_at_information()
    {
        ScriptedOverlayDesigner transport = new(
            ScriptedOverlayDesigner.Respond(HttpStatusCode.ServiceUnavailable),
            ScriptedOverlayDesigner.Throw(new HttpRequestException("unreachable")),
            ScriptedOverlayDesigner.Respond(HttpStatusCode.OK, TwoOverlayListing()));
        var harness = SeederHarness.Create(transport);
        await harness.StartAsync();

        (await harness.WaitForDelayAsync()).ShouldBeTrue(harness.Transcript());
        harness.Clock.Advance(TimeSpan.FromSeconds(2));
        (await harness.WaitForRequestsAsync(2)).ShouldBeTrue(harness.Transcript());
        (await harness.WaitForDelayAsync()).ShouldBeTrue(harness.Transcript());
        harness.Clock.Advance(TimeSpan.FromSeconds(4));
        (await harness.WaitForLogAsync(m => m.Contains("seeded with", StringComparison.Ordinal)))
            .ShouldBeTrue(harness.Transcript());
        await harness.StopAsync();

        var seeded = harness.Logger.Entries
            .Where(entry => entry.Message.Contains("seeded with", StringComparison.Ordinal))
            .ToList();
        seeded.ShouldHaveSingleItem(harness.Transcript());
        seeded[0].Level.ShouldBe(LogLevel.Information);
        seeded[0].Message.ShouldBe("ReverseIndex seeded with 2 published overlays.");
        harness.Logger.Entries.Count(entry => entry.Level == LogLevel.Warning)
            .ShouldBe(2, "one Warning per failed attempt. " + harness.Transcript());
    }

    // ---- starting never waits on the seed (FR-003, FR-005) ----

    [Fact]
    public async Task StartAsync_returns_while_the_first_attempt_is_still_pending()
    {
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ScriptedOverlayDesigner transport = new(
            ScriptedOverlayDesigner.HangUntil(release.Task, HttpStatusCode.OK, TwoOverlayListing()));
        var harness = SeederHarness.Create(transport);

        try
        {
            // WaitAsync inside StartAsync turns "blocked on the seed" into a failure, not a hang.
            await harness.StartAsync();

            harness.Index.AllOverlays().ShouldBeEmpty("the first attempt has not been answered yet");
        }
        finally
        {
            release.SetResult();
        }

        (await harness.WaitForLogAsync(m => m.Contains("seeded with 2", StringComparison.Ordinal)))
            .ShouldBeTrue(harness.Transcript());
        await harness.StopAsync();
    }

    [Fact]
    public async Task With_overlay_designer_unreachable_the_host_starts_and_the_seed_keeps_retrying()
    {
        ScriptedOverlayDesigner transport = new(
            ScriptedOverlayDesigner.Throw(new HttpRequestException("overlay-designer unreachable")));
        var harness = SeederHarness.Create(transport);

        await harness.StartAsync();

        (await harness.WaitForDelayAsync()).ShouldBeTrue(harness.Transcript());
        harness.Clock.Advance(TimeSpan.FromSeconds(2));
        (await harness.WaitForRequestsAsync(2)).ShouldBeTrue(
            "the seed keeps retrying in the background. " + harness.Transcript());
        await harness.StopAsync();
    }

    [Fact]
    public async Task Stopping_between_two_attempts_ends_the_loop_and_logs_nothing_for_the_cancellation()
    {
        ScriptedOverlayDesigner transport = new(
            ScriptedOverlayDesigner.Respond(HttpStatusCode.ServiceUnavailable));
        var harness = SeederHarness.Create(transport);
        await harness.StartAsync();
        (await harness.WaitForDelayAsync()).ShouldBeTrue(harness.Transcript());

        await harness.StopAsync();

        harness.Clock.Advance(TimeSpan.FromHours(1));
        await Task.Delay(100);
        transport.RequestCount.ShouldBe(1, "a stopped loop makes no further request. " + harness.Transcript());
        harness.Logger.Entries.ShouldHaveSingleItem(
            "only the failed attempt is logged, not the cancellation. " + harness.Transcript());
        harness.Logger.Entries.Any(entry => entry.Exception is OperationCanceledException)
            .ShouldBeFalse("the cancellation is not a failure. " + harness.Transcript());
    }

    [Fact]
    public async Task Stopping_during_a_request_that_fails_with_another_exception_does_not_fault_the_host_service()
    {
        ScriptedOverlayDesigner transport = new(async (_, cancellationToken) =>
        {
            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw new IOException("connection aborted by shutdown");
            }

            throw new InvalidOperationException("unreachable");
        });
        var harness = SeederHarness.Create(transport);
        await harness.StartAsync();
        (await harness.WaitForRequestsAsync(1)).ShouldBeTrue(harness.Transcript());

        await harness.StopAsync();

        var executeTask = ((BackgroundService)harness.Seeder).ExecuteTask.ShouldNotBeNull();
        executeTask.IsFaulted.ShouldBeFalse(
            "a failure caused by the host stopping is not a fault of the service. " + harness.Transcript());
    }

    // ---- a late listing never undoes an event (FR-006) ----

    [Fact]
    public async Task An_overlay_archived_while_the_listing_was_in_flight_stays_gone()
    {
        InMemoryReverseIndex index = new();
        ScriptedOverlayDesigner transport = new(
            ScriptedOverlayDesigner.RespondAfter(
                () => index.TryRemoveOverlay(FirstOverlay, 1),
                HttpStatusCode.OK,
                TwoOverlayListing()));
        var harness = SeederHarness.Create(transport, index);
        await harness.StartAsync();

        (await harness.WaitForLogAsync(m => m.Contains("seeded with", StringComparison.Ordinal)))
            .ShouldBeTrue(harness.Transcript());
        await harness.StopAsync();

        index.LookupLabelTexts(FirstOverlay).ShouldBeNull("the archive event was handled before the listing was applied");
        index.LookupLabelTexts(SecondOverlay).ShouldNotBeNull();
        harness.Logger.Entries.ShouldContain(
            entry => entry.Message == "ReverseIndex seeded with 1 published overlays.",
            "an overlay skipped because an event got there first is not counted. " + harness.Transcript());
    }

    [Fact]
    public async Task An_overlay_republished_while_the_listing_was_in_flight_keeps_its_newer_text()
    {
        InMemoryReverseIndex index = new();
        ScriptedOverlayDesigner transport = new(
            ScriptedOverlayDesigner.RespondAfter(
                () => index.TryUpsertOverlayReferences(FirstOverlay, 1, ["T4 {{alpha}}"]),
                HttpStatusCode.OK,
                Listing((FirstOverlay, "T3 {{alpha}}"))));
        var harness = SeederHarness.Create(transport, index);
        await harness.StartAsync();

        (await harness.WaitForLogAsync(m => m.Contains("seeded with", StringComparison.Ordinal)))
            .ShouldBeTrue(harness.Transcript());
        await harness.StopAsync();

        index.LookupLabelTexts(FirstOverlay).ShouldBe(["T4 {{alpha}}"]);
    }

    private static async Task AssertRecoversOnSecondAttemptAsync(ScriptedOverlayDesigner.Step firstAttempt)
    {
        ScriptedOverlayDesigner transport = new(
            firstAttempt,
            ScriptedOverlayDesigner.Respond(HttpStatusCode.OK, TwoOverlayListing()));
        var harness = SeederHarness.Create(transport);
        await harness.StartAsync();

        (await harness.WaitForDelayAsync()).ShouldBeTrue(
            "a failed first attempt schedules a retry. " + harness.Transcript());
        harness.Clock.Advance(TimeSpan.FromSeconds(2));
        (await harness.WaitForLogAsync(m => m.Contains("seeded with 2", StringComparison.Ordinal)))
            .ShouldBeTrue(harness.Transcript());
        await harness.StopAsync();

        harness.Index.AllOverlays().ShouldBe([FirstOverlay, SecondOverlay], ignoreOrder: true);
        transport.RequestCount.ShouldBe(2, harness.Transcript());
    }

    /// <summary>
    /// FR-007 / FR-008. The failure line names the attempt and the delay to the
    /// next one (the delay rendered as a <see cref="TimeSpan"/>, <c>00:00:02</c>
    /// after attempt 1) and makes none of the promises that were false for an
    /// overlay published before the process started.
    /// </summary>
    private static void AssertNamesAttemptAndDelayButNoFalsePromise(string message, int attempt, string delay)
    {
        message.ShouldContain($"attempt {attempt}", Case.Insensitive, message);
        message.ShouldContain(delay, Case.Sensitive, message);
        foreach (var banned in new[] { "events arrive", "self-heal", "will populate", "will kick in", "restarted" })
        {
            message.Contains(banned, StringComparison.OrdinalIgnoreCase)
                .ShouldBeFalse($"the message must not say '{banned}': '{message}'");
        }
    }

    // ---- scaffolding ----

    private static ManualTimeProvider NewClock() =>
        new(new DateTimeOffset(2026, 10, 27, 8, 0, 0, TimeSpan.Zero));

    private static async Task<Seed> RunAsync(HttpStatusCode status, string body = "{}")
    {
        StubOverlayDesigner transport = new(status, body);
        SingleClientFactory factory = new(
            new HttpClient(transport) { BaseAddress = new Uri("http://overlay-designer") });
        InMemoryReverseIndex index = new();
        CapturingLogger<ReverseIndexSeederHostedService> logger = new();

        ReverseIndexSeederHostedService seeder = new(factory, index, new NothingToCatchUp(), logger, NewClock());
        await seeder.StartAsync(CancellationToken.None);
        await SeederHarness.WaitForFirstLogAsync(logger);
        await seeder.StopAsync(CancellationToken.None);

        return new Seed(logger, index, transport, factory);
    }

    /// <summary>Everything that was logged, so a failure names the level and the words.</summary>
    private static string Transcript(Seed seed) =>
        "logged: " + string.Join(
            " | ", seed.Logger.Entries.Select(entry => $"[{entry.Level}] {entry.Message}"));

    private sealed record Seed(
        CapturingLogger<ReverseIndexSeederHostedService> Logger,
        InMemoryReverseIndex Index,
        StubOverlayDesigner Transport,
        SingleClientFactory Factory);

    /// <summary>
    /// One prepared answer, and the <c>Authorization</c> header the request
    /// carried. Hand-written (ADR-0054) and at the transport seam because the
    /// header is what spec 126 adds — a double standing in for the seeder's
    /// collaborators could not see it.
    /// </summary>
    private sealed class StubOverlayDesigner(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public string? Authorization { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Authorization = request.Headers.Authorization?.ToString();

            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            });
        }
    }

    /// <summary>
    /// Hands back one prepared client whatever name is asked for, recording the
    /// names. Mirrors <c>Integration.Tests.Fixtures.FakeHttpClientFactory</c>;
    /// copied rather than shared, since test projects do not reference one
    /// another.
    /// </summary>
    private sealed class SingleClientFactory(HttpClient client) : IHttpClientFactory
    {
        public List<string> RequestedNames { get; } = [];

        public HttpClient CreateClient(string name)
        {
            RequestedNames.Add(name);
            return client;
        }
    }

    /// <summary>
    /// The shape <c>EnsureSuccessStatusCode()</c> throws inside
    /// <c>ClientCredentialsTokenProvider.MintAsync</c> when Keycloak refuses
    /// the client, after ADR-0143's <c>RetryEveryMethod</c> attempts are spent.
    /// </summary>
    private static HttpRequestException RefusedMint() =>
        new(
            "Response status code does not indicate success: 401 (Unauthorized).",
            inner: null,
            statusCode: HttpStatusCode.Unauthorized);

    /// <summary>
    /// The throwing sibling of <see cref="RunAsync"/>, kept separate so the
    /// answering runner and its stub stay exactly as the existing facts left
    /// them. There is no <c>Authorization</c> header to observe here: the
    /// failure happens in the handler pipeline before a request is answered.
    /// </summary>
    private static async Task<FailedSeed> RunThrowingAsync(Exception failure)
    {
        ThrowingOverlayDesigner transport = new(failure);
        SingleClientFactory factory = new(
            new HttpClient(transport) { BaseAddress = new Uri("http://overlay-designer") });
        InMemoryReverseIndex index = new();
        CapturingLogger<ReverseIndexSeederHostedService> logger = new();

        ReverseIndexSeederHostedService seeder = new(factory, index, new NothingToCatchUp(), logger, NewClock());
        await seeder.StartAsync(CancellationToken.None);
        await SeederHarness.WaitForFirstLogAsync(logger);
        await seeder.StopAsync(CancellationToken.None);

        return new FailedSeed(logger, index);
    }

    /// <summary>Everything that was logged, so a failure names the level and the words.</summary>
    private static string FailureTranscript(FailedSeed seed) =>
        "logged: " + string.Join(
            " | ", seed.Logger.Entries.Select(entry => $"[{entry.Level}] {entry.Message}"));

    private sealed record FailedSeed(
        CapturingLogger<ReverseIndexSeederHostedService> Logger,
        InMemoryReverseIndex Index);

    /// <summary>
    /// A transport that never answers. Stands in for the whole named client's
    /// pipeline: in production the exception is raised by the token handler in
    /// front of the request, and the seeder cannot tell the difference — both
    /// arrive out of <c>client.GetAsync(...)</c>.
    /// </summary>
    private sealed class ThrowingOverlayDesigner(Exception failure) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromException<HttpResponseMessage>(failure);
    }
}
