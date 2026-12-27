using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;
using SmartSentinelEye.Integration.Tests.Builders.LayoutComposition;
using SmartSentinelEye.Integration.Tests.Builders.SystemVariables;
using SmartSentinelEye.Integration.Tests.Fixtures;
using SmartSentinelEye.LayoutComposition.Infrastructure.Broadcasting;

namespace SmartSentinelEye.Integration.Tests.SystemVariables;

/// <summary>
/// Spec 063 T002 (#2012) — the seam that had no test: an operator's value
/// change arriving as a <c>ResolvedOverlayTextChanged</c> frame on a real hub
/// connection, in the fab the change happened in and nowhere else.
///
/// <para>
/// <b>Why this level exists.</b> Nine unit tests pass over this path today —
/// six on the producer, three on the consumer — and the defect lives in the
/// gap between them. The producer's tests assert nothing about
/// <c>EventMetadata.Fab</c>; the consumer's tests build their own metadata
/// with a fab already in it. Neither suite can see a producer that publishes
/// no fab into a consumer that drops what carries none. Only a test that
/// crosses the seam can, and until this file there was none.
/// </para>
///
/// <para>
/// <b>What this proves.</b> The whole server-side path: the domain event, the
/// Postgres outbox, RabbitMQ, the LayoutComposition subscriber, the fab guard,
/// the broadcaster, the SignalR group, and a real subscribed client. And that
/// it reaches that fab only.
/// </para>
///
/// <para>
/// <b>What this does not prove.</b> That a React tile re-renders. The client
/// here is a .NET <see cref="HubConnection"/> on a socket, not a browser: no
/// RTK cache, no <c>useLabelDelay</c>, no DOM. A green run of this file with a
/// broken <c>CellPage</c> still means a dark wall. The e2e span check in
/// <c>e2e/kiosk-shows-a-label-over-video.spec.ts</c> is the only level with a
/// tile.
/// </para>
///
/// <para>
/// <b>Which tests were red before the fix.</b> Every test here that awaits a
/// frame, because before the fix no frame was sent at all:
/// <see cref="A_value_change_reaches_a_hub_client_in_the_fab_it_changed_in"/>,
/// <see cref="Successive_value_changes_carry_strictly_increasing_versions"/>,
/// and the positive half of
/// <see cref="A_munich_value_change_reaches_munich_and_not_dresden"/>.
/// </para>
///
/// <para>
/// <b>Why the fab assertion is not its own test.</b> On a trigger of its own,
/// "no dresden frame" is trivially true whenever nothing is sent to anyone —
/// it would pass against the defect, and against a broadcaster that had
/// stopped working entirely. Holding both connections over <b>one</b> write
/// makes the munich arrival the positive control for the dresden silence, so
/// the two cannot disagree about timing. That is the shape
/// <c>OverlayFrameFabScopingIntegrationTests</c> uses, and citing that file as
/// precedent while splitting the directions across two triggers was the defect
/// this file carried.
/// </para>
///
/// <para>
/// <see cref="A_refused_value_change_pushes_no_frame_to_anyone"/> keeps that
/// weakness by necessity: a refused write produces no frame anywhere, so there
/// is nothing to control against and its 400 is the only positive signal
/// available. It was green before the fix for the wrong reason — nothing was
/// sent to anyone, so "not to anybody" was free — and is written down anyway,
/// so a later reader does not mistake its green for coverage that predates the
/// fix. It, with the scoping test above, is what would catch the wrong fix:
/// broadcasting to everyone when the fab is missing (ADR-0115, spec 017
/// FR-015).
/// </para>
///
/// <para>
/// <b>Spec 067 T002 (#2069) — the group is not the whole answer.</b> Every
/// assertion above is about <i>who</i> a frame is sent to, and all of them hold.
/// What none of them looks at is whether the frame says <i>whose</i> it is. An
/// overlay is a fab-neutral template (ADR-0115), so the same overlay identifier
/// is legitimately pushed by every fab, and a principal holding two fabs joins
/// two groups and correctly receives both plants' frames — with nothing on the
/// wire to tell them apart.
/// <see cref="A_frame_a_two_fab_screen_receives_names_the_fab_it_belongs_to"/>
/// is that gap, and it is the one test here that is red today.
/// </para>
///
/// <para>
/// <b>The fix does not stop that frame arriving, and this file must not be read
/// as if it did.</b> A console holding two fabs receiving both fabs' frames is
/// correct group behaviour, green today and green afterwards. What the fix
/// changes is that the frame becomes self-describing, so a wall can refuse what
/// is not its own. <b>The refusal is asserted in the kiosk's
/// <c>CellPage.test.tsx</c> and nowhere at this level</b> — a reader who expects
/// the arrival below to go silent after the fix will read a correct green as a
/// regression.
/// </para>
/// </summary>
[Collection(AspireCollection.Name)]
public sealed class ResolvedTextReachesItsFabTests(AspireFixture aspire) : IAsyncLifetime
{
    private const string DresdenOperator = "op-dresden@dresden.test";

    /// <summary>
    /// The seeded principal holding <c>/fabs/munich</c> <b>and</b>
    /// <c>/fabs/dresden</c> — the screen the missing fab on the wire is
    /// invisible to.
    /// </summary>
    private const string MultiFabOperator = "op-multi@smart-sentinel-eye.test";

    private const string DresdenOperatorPassword = SeededCredentials.OpDresden;
    private const string MultiFabOperatorPassword = SeededCredentials.OpMulti;

    /// <summary>
    /// How long to wait for a frame that should arrive. Generous against the
    /// ~1 s push budget the sibling hub tests use, so a slow stack reads as
    /// slow rather than as a dropped frame.
    /// </summary>
    private static readonly TimeSpan FrameWindow = TimeSpan.FromSeconds(20);

    /// <summary>
    /// The ceiling the push leg is asserted against — <b>not</b> the 200 ms
    /// budget, which this instrument cannot read (cold JIT, container
    /// scheduling, shared CI). Phase 5 measured this exact server-side leg at
    /// <b>555 ms and 758 ms on a cold stack</b>, so 5 s sits roughly 6.6x above
    /// the worst figure anyone has observed and four times below
    /// <see cref="FrameWindow"/>. Both margins are deliberate: a bound at
    /// <see cref="FrameWindow"/> would assert nothing at all, because the wait
    /// has already ended by then, and a bound near the observed figures
    /// (800 ms, as the sibling NFR test uses for a different instrument) would
    /// flake on a cold stack and be deleted by the next person.
    /// </summary>
    private const long PushCeilingMs = 5_000;

    /// <summary>
    /// How long to wait before concluding a frame is not coming. Same constant
    /// and same reasoning as <c>OverlayFrameFabScopingIntegrationTests</c>.
    /// </summary>
    private static readonly TimeSpan SilenceWindow = TimeSpan.FromSeconds(6);

    /// <summary>
    /// A timeout is a weak failure signal — an unbootable stack and a dropped
    /// frame look identical. This names the log line that tells them apart.
    /// </summary>
    private const string NoFrameDiagnostic =
        "no ResolvedOverlayTextChanged frame reached the munich connection — check the "
        + "LayoutComposition log for `ResolvedOverlayTextChangedWithoutFab`, which means the "
        + "producer published the event with no fab";

    public async ValueTask InitializeAsync()
    {
        await aspire.ResetSystemVariablesAsync();
        await aspire.ResetLayoutCompositionAsync();
        await aspire.ResetOverlayDesignerAsync();
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    /// <summary>
    /// FR-001, FR-003 and FR-006. The happy path of user story 1: a value set
    /// in munich arrives on a munich screen that was already connected.
    ///
    /// <para>
    /// The figure printed here is constitution §IV's <c>event → overlay
    /// state</c> leg (200 ms), both stamps taken by this process on one clock.
    /// It is <b>server-side only</b> — it excludes the browser, the React
    /// re-render and the label hold.
    /// </para>
    /// </summary>
    [Fact]
    public async Task A_value_change_reaches_a_hub_client_in_the_fab_it_changed_in()
    {
        (var variableName, var overlay) = await AMunichOverlayBoundToAVariableAsync();

        (var munich, var munichFrames) =
            await ListenAsync(await AdminTokenAsync());

        await using (munich)
        {
            var arrival = munichFrames.GetOrAdd(overlay, _ => new()).Task;

            using var variables = await aspire.CreateAdminClientAsync("system-variables");
            (await VariableRequests.SetValueAsync(variables, variableName, "82.5")).EnsureSuccessStatusCode();

            // The clock starts when the write returns, so the figure is the
            // push leg and not the write. The window is cancelled as soon as
            // the race is decided, so a won race does not leave a 20 s timer
            // ticking behind every run of this file.
            using CancellationTokenSource window = new();
            var stopwatch = Stopwatch.StartNew();
            await Task.WhenAny(arrival, Task.Delay(FrameWindow, window.Token));
            stopwatch.Stop();
            await window.CancelAsync();

            arrival.IsCompletedSuccessfully.ShouldBeTrue(NoFrameDiagnostic);

            var frame = await arrival;
            frame.ResolvedText.ShouldBe("Line 1: 82.5");

            // A frame the kiosk would discard is not a delivered frame: the
            // drop guard in `CellPage.tsx` compares against `?? 0`, so a
            // version 0 never reaches a tile. Monotonicity across writes is
            // asserted by Successive_value_changes_carry_strictly_increasing_versions.
            frame.Version.ShouldBeGreaterThan(0);

            // The artefact. See PushCeilingMs for why the assertion below is a
            // regression ceiling rather than the budget.
            Console.WriteLine(
                $"[#2012 §IV event -> overlay state] value write returned -> ResolvedOverlayTextChanged "
                + $"frame on a subscribed munich hub client: {stopwatch.ElapsedMilliseconds} ms "
                + $"(budget 200 ms; asserted ceiling {PushCeilingMs} ms; server-side only — excludes "
                + $"the browser, the React re-render and the ADR-0129 label hold)");

            stopwatch.ElapsedMilliseconds.ShouldBeLessThan(PushCeilingMs);
        }
    }

    /// <summary>
    /// The wall is already up and shows the placeholder of a name nobody has defined yet. The first
    /// placeholder is defined beforehand, so the test can tell when the label is indexed.
    /// </summary>
    [Fact]
    public async Task A_variable_defined_with_an_initial_value_reaches_a_wall_that_already_shows_its_placeholder()
    {
        using var variables = await aspire.CreateAdminClientAsync("system-variables");
        var known = await DefineNumberInMunichAsync(variables);
        var later = VariableRequests.UniqueName();
        var overlay = await PublishOnAMunichWallAsync(variables, $"{{{{{known}}}}} / {{{{{later}}}}}", known);

        (var munich, var munichFrames) = await ListenAsync(await AdminTokenAsync());

        await using (munich)
        {
            await DefineNumberInMunichAsync(variables, later, "82.5");

            var frame = await munichFrames.GetOrAdd(overlay, _ => new()).Task.WaitAsync(FrameWindow);

            frame.ResolvedText.ShouldBe("0 / 82.5");
        }
    }

    /// <summary>
    /// FR-003, and the failure direction that actually matters. "Doesn't
    /// update" is an annoyance; "updates on the wrong wall" puts one plant's
    /// production figure on another plant's screens.
    ///
    /// <para>
    /// Both directions on <b>one</b> write, holding both connections, so the
    /// munich arrival is the positive control for the dresden silence and the
    /// two cannot disagree about timing. See the class remarks for why the
    /// dresden half asserts nothing on its own.
    /// </para>
    /// </summary>
    [Fact]
    public async Task A_munich_value_change_reaches_munich_and_not_dresden()
    {
        (var variableName, var overlay) = await AMunichOverlayBoundToAVariableAsync();

        (var munich, var munichFrames) =
            await ListenAsync(await AdminTokenAsync());
        (var dresden, var dresdenFrames) =
            await ListenAsync(await aspire.GetAccessTokenAsync(DresdenOperator, DresdenOperatorPassword));

        await using (munich)
        await using (dresden)
        {
            using var variables = await aspire.CreateAdminClientAsync("system-variables");
            (await VariableRequests.SetValueAsync(variables, variableName, "82.5")).EnsureSuccessStatusCode();

            // Munich's published layout shows the overlay, so munich is told.
            // Awaiting it here is what makes the line below an assertion: with
            // no frame proven to have been sent, "not to dresden" is free.
            var frame = await munichFrames.GetOrAdd(overlay, _ => new()).Task
                .WaitAsync(FrameWindow);
            frame.ResolvedText.ShouldBe("Line 1: 82.5");

            dresdenFrames.GetOrAdd(overlay, _ => new()).Task.IsCompleted.ShouldBeFalse(
                "a dresden screen was told a munich variable's value");
        }
    }

    /// <summary>
    /// FR-006, and the property the kiosk silently depends on. The tile's drop
    /// guard (<c>onResolvedOverlayTextChanged</c> in <c>CellPage.tsx</c>)
    /// discards any frame whose version is not strictly higher than the last it
    /// applied. A producer that repeated or lowered a version would leave every
    /// wall frozen on its first value while every server-side assertion above
    /// stayed green — the frames arrive, they are simply thrown away on receipt.
    /// </summary>
    [Fact]
    public async Task Successive_value_changes_carry_strictly_increasing_versions()
    {
        (var variableName, var overlay) = await AMunichOverlayBoundToAVariableAsync();

        (var munich, var munichFrames) =
            await ListenAsync(await AdminTokenAsync());

        await using (munich)
        {
            using var variables = await aspire.CreateAdminClientAsync("system-variables");

            var first = await WriteAndAwaitFrameAsync(
                variables, munichFrames, variableName, overlay, "82.5");
            var second = await WriteAndAwaitFrameAsync(
                variables, munichFrames, variableName, overlay, "91.5");

            first.ResolvedText.ShouldBe("Line 1: 82.5");
            second.ResolvedText.ShouldBe("Line 1: 91.5");
            second.Version.ShouldBeGreaterThan(first.Version);
        }
    }

    /// <summary>
    /// The bad-request shape. A value the variable's declared type refuses is
    /// answered 400, and nothing is pushed to anyone — a rejected write must
    /// not move a label on any wall.
    ///
    /// <para>
    /// The one test here with no positive control, because a refused write
    /// produces no frame to control against — see the class remarks.
    /// </para>
    /// </summary>
    [Fact]
    public async Task A_refused_value_change_pushes_no_frame_to_anyone()
    {
        (var variableName, var overlay) = await AMunichOverlayBoundToAVariableAsync();

        (var munich, var munichFrames) =
            await ListenAsync(await AdminTokenAsync());
        (var dresden, var dresdenFrames) =
            await ListenAsync(await aspire.GetAccessTokenAsync(DresdenOperator, DresdenOperatorPassword));

        await using (munich)
        await using (dresden)
        {
            using var variables = await aspire.CreateAdminClientAsync("system-variables");

            var refused = await VariableRequests.SetValueAsync(
                variables, variableName, "not-a-number");
            refused.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

            await Task.Delay(SilenceWindow);

            munichFrames.GetOrAdd(overlay, _ => new()).Task.IsCompleted.ShouldBeFalse(
                "a refused write pushed a frame to munich");
            dresdenFrames.GetOrAdd(overlay, _ => new()).Task.IsCompleted.ShouldBeFalse(
                "a refused write pushed a frame to dresden");
        }
    }

    /// <summary>
    /// Spec 067 T002 (#2069), FR-004 — the frame names the fab it belongs to.
    ///
    /// <para>
    /// <b>One write, three connections</b>, for the reason in the class
    /// remarks: the two arrivals are the positive control for the munich
    /// silence, so the three cannot disagree about timing.
    /// </para>
    ///
    /// <para>
    /// The first three assertions are the existing, correct behaviour and are
    /// green on both sides of the fix — including the <c>op-multi</c> arrival,
    /// which is the hazard rather than a bug: a console holding both fabs is
    /// <i>meant</i> to receive both. The last is the red. Ordered so that a
    /// broken stack fails on an arrival, visibly, rather than on a missing
    /// field.
    /// </para>
    /// </summary>
    [Fact]
    public async Task A_frame_a_two_fab_screen_receives_names_the_fab_it_belongs_to()
    {
        (var variableName, var overlay) = await AMunichOverlayBoundToAVariableAsync();
        await AlsoDefinedInDresdenAsync(variableName);

        (var munich, var munichFrames) =
            await ListenAsync(await AdminTokenAsync());
        (var dresden, var dresdenFrames) =
            await ListenAsync(await aspire.GetAccessTokenAsync(DresdenOperator, DresdenOperatorPassword));
        (var bothFabs, var bothFabsFrames) =
            await ListenAsync(await aspire.GetAccessTokenAsync(MultiFabOperator, MultiFabOperatorPassword));

        await using (munich)
        await using (dresden)
        await using (bothFabs)
        {
            using var variables = await aspire.CreateAuthenticatedClientAsync(
                "system-variables", MultiFabOperator, MultiFabOperatorPassword);
            (await SetDresdenValueAsync(variables, variableName, "63.5")).EnsureSuccessStatusCode();

            // The dresden-only screen is told. Awaiting it first is what makes
            // the munich silence below an assertion rather than a free pass.
            var toDresden = await dresdenFrames.GetOrAdd(overlay, _ => new()).Task
                .WaitAsync(FrameWindow);
            toDresden.ResolvedText.ShouldBe("Line 1: 63.5");

            // And so is the screen holding both fabs — correctly, because it
            // joined the dresden group. This does not change with the fix.
            var toBothFabs = await bothFabsFrames.GetOrAdd(overlay, _ => new()).Task
                .WaitAsync(FrameWindow);
            toBothFabs.ResolvedText.ShouldBe("Line 1: 63.5");

            munichFrames.GetOrAdd(overlay, _ => new()).Task.IsCompleted.ShouldBeFalse(
                "a munich-only screen was told a dresden variable's value");

            // The red. The frame op-multi received is indistinguishable from
            // the munich frame it would have received for the same overlay, so
            // a wall bound to that overlay applies whichever arrives.
            toBothFabs.Fab.ShouldBe(
                "dresden",
                "the frame carries no fab, so a screen holding two fabs cannot tell "
                + "dresden's production figure from its own plant's (#2069)");
        }
    }

    [Fact]
    public async Task Two_variables_of_one_overlay_changed_at_the_same_time_both_reach_the_newest_frame()
    {
        const int Rounds = 15;

        using var firstOperator = await aspire.CreateAdminClientAsync("system-variables");
        using var secondOperator = await aspire.CreateAdminClientAsync("system-variables");
        var first = await DefineNumberInMunichAsync(firstOperator);
        var second = await DefineNumberInMunichAsync(firstOperator);
        await PublishOnAMunichWallAsync(
            firstOperator, $"A {{{{{first}}}}} B {{{{{second}}}}}", first);

        (var munich, _) = await ListenAsync(await AdminTokenAsync());

        await using (munich)
        {
            ConcurrentQueue<(long Version, string? Text)> frames = new();
            munich.On<JsonElement>(
                nameof(ILayoutLifecycleClient.ResolvedOverlayTextChanged),
                payload => frames.Enqueue((
                    payload.GetProperty("version").GetInt64(),
                    payload.GetProperty("texts")[0].GetProperty("resolved").GetString())));

            // The writes only overlap by chance, so one round could pass without the guarantee.
            List<string> stale = [];
            for (var value = 1; value <= Rounds; value++)
            {
                frames.Clear();
                var responses = await Task.WhenAll(
                    VariableRequests.SetValueAsync(firstOperator, first, $"{value}"),
                    VariableRequests.SetValueAsync(secondOperator, second, $"{value}"));
                responses.ShouldAllBe(response => response.IsSuccessStatusCode);

                var stopwatch = Stopwatch.StartNew();
                while (frames.Count < 2 && stopwatch.Elapsed < FrameWindow)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(20));
                }

                frames.Count.ShouldBe(2, "each write announces its overlay's text once");
                var newest = frames.MaxBy(frame => frame.Version).Text;
                if (newest != $"A {value} B {value}")
                {
                    stale.Add($"{newest} instead of A {value} B {value}");
                }
            }

            stale.ShouldBeEmpty("a wall keeps the highest version, so it would go on showing an old value");
        }
    }

    /// <summary>
    /// The push leg on a warm stack. A single first write is dominated by whatever the process does
    /// for the first time, so it is reported apart from the percentiles.
    /// </summary>
    [Fact]
    [Trait("Category", "Measurement")]
    public async Task How_long_a_warm_value_change_takes_to_reach_a_wall()
    {
        const int Warmups = 10;
        const int Samples = 100;

        using var variables = await aspire.CreateAdminClientAsync("system-variables");
        var variableName = await DefineNumberInMunichAsync(variables);
        await PublishOnAMunichWallAsync(variables, $"Line 1: {{{{{variableName}}}}}", variableName);
        (var munich, _) = await ListenAsync(await AdminTokenAsync());

        await using (munich)
        {
            TaskCompletionSource arrival = new();
            munich.On<JsonElement>(
                nameof(ILayoutLifecycleClient.ResolvedOverlayTextChanged), _ => arrival.TrySetResult());

            List<double> milliseconds = [];
            for (var value = 1; value <= Warmups + Samples; value++)
            {
                arrival = new(TaskCreationOptions.RunContinuationsAsynchronously);
                (await VariableRequests.SetValueAsync(variables, variableName, $"{value}")).EnsureSuccessStatusCode();

                var stopwatch = Stopwatch.StartNew();
                await arrival.Task.WaitAsync(FrameWindow);
                milliseconds.Add(stopwatch.Elapsed.TotalMilliseconds);
            }

            List<double> warm = [.. milliseconds.Skip(Warmups).Order()];
            Console.WriteLine(
                $"[event -> overlay state, warm] first write {milliseconds[0]:F0} ms; then n={Samples}: "
                + $"p50 {warm[Samples / 2]:F0} ms, p95 {warm[Samples * 95 / 100]:F0} ms, max {warm[^1]:F0} ms "
                + "(value write returned -> frame at the hub client; budget 200 ms)");
        }
    }

    // ---- helpers ------------------------------------------------------------

    /// <summary>
    /// What a client reads off the wire. <c>Fab</c> is nullable and read with
    /// <c>TryGetProperty</c> on purpose: there is no such property today
    /// (#2069), and a hard <c>GetProperty</c> would throw inside the listener
    /// every other test in this file shares, turning three unrelated passes
    /// into mystery timeouts. The absence must fail one assertion, not four.
    /// </summary>
    private sealed record ResolvedFrame(Guid Overlay, string? Fab, string ResolvedText, long Version);

    /// <summary>
    /// Writes a value and returns the frame it produced. The completion source
    /// is replaced before the write because it fires once: without the swap the
    /// second write would be answered by the first write's frame, and a version
    /// comparison against a repeated frame proves nothing.
    /// </summary>
    private static async Task<ResolvedFrame> WriteAndAwaitFrameAsync(
        HttpClient variables,
        ConcurrentDictionary<Guid, TaskCompletionSource<ResolvedFrame>> frames,
        string variableName,
        Guid overlay,
        string value)
    {
        TaskCompletionSource<ResolvedFrame> next = new();
        frames[overlay] = next;

        (await VariableRequests.SetValueAsync(variables, variableName, value)).EnsureSuccessStatusCode();

        return await next.Task.WaitAsync(FrameWindow);
    }

    private async Task<(HubConnection Connection, ConcurrentDictionary<Guid, TaskCompletionSource<ResolvedFrame>> Frames)>
        ListenAsync(string accessToken)
    {
        var connection = new HubConnectionBuilder()
            .WithUrl(aspire.HubUri("layout-composition", LayoutLifecycleHub.Path), options =>
            {
                options.AccessTokenProvider = () => Task.FromResult<string?>(accessToken);
            })
            .Build();

        ConcurrentDictionary<Guid, TaskCompletionSource<ResolvedFrame>> frames = new();
        connection.On<JsonElement>(
            nameof(ILayoutLifecycleClient.ResolvedOverlayTextChanged),
            payload =>
            {
                ResolvedFrame frame = new(
                    payload.GetProperty("overlay").GetGuid(),
                    payload.TryGetProperty("fab", out var fab) ? fab.GetString() : null,
                    payload.GetProperty("texts").EnumerateArray().First().GetProperty("resolved").GetString() ?? string.Empty,
                    payload.GetProperty("version").GetInt64());
                frames.GetOrAdd(frame.Overlay, _ => new()).TrySetResult(frame);
            });

        await connection.StartAsync();

        return (connection, frames);
    }

    /// <summary>
    /// Defines the same name a second time, in dresden, so one variable name
    /// exists in two fabs — the arrangement under which the missing fab on the
    /// wire is observable at all.
    ///
    /// <para>
    /// Written as <c>op-multi</c> because the seeded admin holds munich only,
    /// and the fab is named explicitly because ADR-0114 refuses a write from a
    /// caller who holds several and names none.
    /// </para>
    /// </summary>
    private async Task AlsoDefinedInDresdenAsync(string variableName)
    {
        using var variables = await aspire.CreateAuthenticatedClientAsync(
            "system-variables", MultiFabOperator, MultiFabOperatorPassword);

        (await variables.PostAsJsonAsync("/system-variables?fabId=dresden", new DefineVariableBodyBuilder()
            .WithName(variableName)
            .WithType("Number")
            .WithInitialValue("0")
            .WithTruthyLabel((string?)null)
            .WithFalsyLabel((string?)null)
            .Build())).EnsureSuccessStatusCode();
    }

    /// <summary>
    /// <see cref="VariableRequests.SetValueAsync"/> for a named fab. Kept local
    /// rather than widening the shared helper: this is the only caller, and
    /// ADR-0036 has nothing good to say about an abstraction with one user.
    /// </summary>
    private static async Task<HttpResponseMessage> SetDresdenValueAsync(
        HttpClient variables, string name, string value)
    {
        var fetched = await variables.GetAsync($"/system-variables/{name}?fabId=dresden");
        fetched.EnsureSuccessStatusCode();
        var current = await fetched.Content.ReadFromJsonAsync<JsonElement>();

        using HttpRequestMessage request = new(HttpMethod.Put, $"/system-variables/{name}/value?fabId=dresden")
        {
            Content = JsonContent.Create(new SetVariableValueBodyBuilder().WithValue(value).Build()),
        };
        request.Headers.TryAddWithoutValidation(
            "If-Match", $"\"{current.GetProperty("version").GetInt32()}\"");

        return await variables.SendAsync(request);
    }

    private Task<string> AdminTokenAsync() =>
        aspire.GetAdminAccessTokenAsync();

    /// <summary>
    /// The arrangement every test here shares: a munich variable, a published
    /// overlay whose label embeds its placeholder, and a published munich
    /// layout referencing that overlay — the state a fab wall is permanently
    /// in. Returns once the overlay actually resolves, because the reverse
    /// index is populated by an integration event and publish returning is not
    /// enough (the reasoning is <c>NFR_VariableResolutionLatencyTests</c>').
    /// </summary>
    private async Task<(string VariableName, Guid Overlay)> AMunichOverlayBoundToAVariableAsync()
    {
        using var variables = await aspire.CreateAdminClientAsync("system-variables");

        var variableName = await DefineNumberInMunichAsync(variables);
        var overlay = await PublishOnAMunichWallAsync(variables, $"Line 1: {{{{{variableName}}}}}", variableName);

        return (variableName, overlay);
    }

    private static async Task<string> DefineNumberInMunichAsync(HttpClient variables)
    {
        var variableName = VariableRequests.UniqueName();
        await DefineNumberInMunichAsync(variables, variableName, "0");

        return variableName;
    }

    private static async Task DefineNumberInMunichAsync(HttpClient variables, string name, string initialValue)
    {
        (await variables.PostAsJsonAsync("/system-variables", new DefineVariableBodyBuilder()
            .WithName(name)
            .WithType("Number")
            .WithInitialValue(initialValue)
            .WithTruthyLabel((string?)null)
            .WithFalsyLabel((string?)null)
            .Build())).EnsureSuccessStatusCode();
    }

    private async Task<Guid> PublishOnAMunichWallAsync(HttpClient variables, string label, string awaitedVariable)
    {
        using var overlays = await aspire.CreateAdminClientAsync("overlay-designer");

        var overlay = await OverlayRequests.PublishWithLabelAsync(overlays, label, "Res");

        await PublishAMunichLayoutReferencingAsync(overlay);
        await OverlaySnapshotReadiness.WaitUntilResolvableAsync(variables, overlay, awaitedVariable);

        return overlay;
    }

    private async Task PublishAMunichLayoutReferencingAsync(Guid overlay)
    {
        using var layouts = await aspire.CreateAdminClientAsync("layout-composition");

        var createLayoutBody = new CreateLayoutBodyBuilder()
            .WithName($"Wall-{Guid.NewGuid():N}"[..16])
            .WithGrid(1, 1)
            .WithTiles(new LayoutTileBodyBuilder()
                .WithCamera(await LayoutRequests.RegisterCameraAsync(aspire, "munich"))
                .WithOverlay(overlay)
                .At(0, 0)
                .Build())
            .Build();
        var created = await layouts.PostAsJsonAsync("/layouts", createLayoutBody);
        created.EnsureSuccessStatusCode();

        var layout = await created.Content.ReadFromJsonAsync<Guid>();
        (await LayoutRequests.PostAsync(layouts, layout, "revisions/1/publish")).EnsureSuccessStatusCode();
    }
}
