using System.Diagnostics;
using System.Diagnostics.Metrics;
using SmartSentinelEye.Shared.Kernel;

namespace SmartSentinelEye.ServiceDefaults;

/// <summary>
/// Records how long a named segment of the end-to-end latency budget took, as a
/// distribution (spec 024, #1681).
///
/// <para>
/// The constitution calls the budget sacred and §VII says a leg without a
/// dashboard cannot ship. Six legs shipped. Nothing in this system recorded how
/// long any of them took, and the cost of that is on record: spec 023 found the
/// first event after a cold start taking twelve to fourteen seconds against a
/// 200 ms leg, unnoticed until a test written for another purpose happened to
/// time it.
/// </para>
///
/// <para>
/// <b>A histogram rather than a gauge, because a budget is a claim about the
/// tail.</b> Spec 023 gave one leg trace spans, which answer "where did this
/// event go" — a different question from "is this leg holding", and one that
/// cannot be answered from a single traversal however well traced.
/// </para>
///
/// <para>
/// <b>Every measurement says whether it covers a whole leg.</b> It usually does
/// not: see <see cref="LatencySegment"/>. The flag rides on the measurement
/// rather than living in a document, because a number that quietly means less
/// than its name is how this programme keeps getting caught.
/// </para>
/// </summary>
public static class LatencyBudget
{
    /// <summary>
    /// Registered with the OpenTelemetry meter provider in
    /// <c>Extensions.ConfigureOpenTelemetry</c>. A meter nobody registers
    /// records into nothing and raises no error, which is the same silence as
    /// an unregistered trace source.
    /// </summary>
    public const string MeterName = "SmartSentinelEye.Latency";

    /// <summary>
    /// Above this, a measurement is describing something other than a journey
    /// — a suspended tab, a stopped debugger, a clock that moved. Three hundred
    /// times the largest leg budget, so it can only ever catch the absurd.
    /// </summary>
    private static readonly TimeSpan AbsurdlyLong = TimeSpan.FromSeconds(60);

    private static readonly Meter Meter = new(MeterName);

    private static readonly Histogram<double> Elapsed = Meter.CreateHistogram<double>(
        name: "sse.latency.segment.duration",
        unit: "ms",
        description: "Time taken by one named segment of the end-to-end latency budget.");

    // Its own instrument, without a leg or a budget: a scene switch is not on the budgeted path (ADR-0157).
    private static readonly Histogram<double> SceneSwitch = Meter.CreateHistogram<double>(
        name: "sse.latency.scene_switch.duration",
        unit: "ms",
        description: "Time from a plant-floor event being accepted to the push of the scene switch it caused.");

    /// <summary>Records one rule-driven scene switch, under the same guards as a segment.</summary>
    public static void RecordSceneSwitch(TimeSpan elapsed)
    {
        if (elapsed >= TimeSpan.Zero && elapsed <= AbsurdlyLong)
        {
            SceneSwitch.Record(elapsed.TotalMilliseconds);
        }
    }

    /// <summary>
    /// Records one traversal. Tags carry the leg and its budget so a reader can
    /// tell a pass from a breach without knowing the constitution (FR-003), and
    /// carry <c>segment.is_whole_leg</c> so nobody reads a fragment as the leg.
    /// </summary>
    public static void Record(LatencySegment segment, TimeSpan elapsed) =>
        Record(segment, elapsed, camera: null);

    /// <summary>
    /// Records one traversal, attributed to the camera it was observed on.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Optional because most legs have no camera to name — Camera → SFU and
    /// Event → overlay state are not per-tile — and a required parameter would
    /// make every other caller invent one.
    /// </para>
    /// <para>
    /// The kiosk legs do have one, and without it a wall reports a single
    /// blended histogram per segment: one frozen tile among four disappears
    /// into the average, which is most of the reason to measure per tile
    /// (#1931). The endpoint already refuses a report that does not name its
    /// camera; this is where that name stops being discarded.
    /// </para>
    /// </remarks>
    public static void Record(LatencySegment segment, TimeSpan elapsed, Guid? camera)
    {
        Ensure.That(segment).IsNotNull();

        // Negative elapsed is possible and must not be recorded as fast: legs
        // that span two machines compare two clocks, fabs step theirs with PTP,
        // and a stepped clock can put the end before the start (FR-010).
        if (elapsed < TimeSpan.Zero)
        {
            return;
        }

        // Absurdly long is not a slow journey either (spec 040). Browsers
        // throttle backgrounded tabs, so a kiosk whose page was hidden for a
        // minute reports a figure describing the throttling rather than the
        // leg. Not a budget check — the slowest leg here is budgeted at 200 ms,
        // so a ceiling three hundred times that only catches measurements that
        // cannot be describing a journey at all.
        if (elapsed > AbsurdlyLong)
        {
            return;
        }

        TagList tags =
        [
            new("segment", segment.Name),
            new("leg", segment.Leg),
            new("leg.budget_ms", segment.LegBudgetMilliseconds),
            new("segment.is_whole_leg", segment.IsWholeLeg),
        ];

        // Added only when there is one, so the legs without a camera do not
        // carry an empty dimension that reads as a real value.
        if (camera is not null)
        {
            tags.Add("camera", camera.Value.ToString());
        }

        Elapsed.Record(elapsed.TotalMilliseconds, tags);
    }
}

/// <summary>
/// A named span of time that some part of the budget covers, and whether it
/// covers all of it.
///
/// <para>
/// <b>Why segments and not legs.</b> ADR-0015 defines
/// <c>event → overlay state</c> as RabbitMQ + projection: from an event being
/// accepted to its effect being applied. No service sees both ends. The
/// ingestion timestamp travels on <c>FabEventIngestedV1</c> and stops there —
/// Automation mints fresh metadata when it publishes downstream, so the service
/// that applies the effect cannot know when the event arrived.
/// </para>
///
/// <para>
/// Measuring the whole leg therefore needs a timestamp propagated through the
/// chain, which is a contract change. Spec 024 raises that rather than making
/// it quietly, and records what can be measured today with
/// <see cref="IsWholeLeg"/> set to <c>false</c>.
/// </para>
/// </summary>
public sealed record LatencySegment
{
    private LatencySegment(string name, string leg, double legBudgetMilliseconds, bool isWholeLeg)
    {
        Name = name;
        Leg = leg;
        LegBudgetMilliseconds = legBudgetMilliseconds;
        IsWholeLeg = isWholeLeg;
    }

    public string Name { get; }

    /// <summary>The ADR-0015 leg this segment falls inside.</summary>
    public string Leg { get; }

    /// <summary>The whole leg's budget, even when this segment is part of it.</summary>
    public double LegBudgetMilliseconds { get; }

    /// <summary>
    /// False when the segment is a fragment. A dashboard comparing a fragment
    /// to the leg's budget is comparing the wrong things, and it should be able
    /// to say so.
    /// </summary>
    public bool IsWholeLeg { get; }

    /// <summary>
    /// The whole `event → overlay state` leg as ADR-0015 defines it: a
    /// plant-floor event being accepted through to its effect being applied.
    ///
    /// <para>
    /// Spec 024 could not record this and defined a fragment instead, which it
    /// deliberately never fed — a fragment reported against the leg's 200 ms
    /// budget would have looked like the leg passing. Spec 025 carried the
    /// acceptance moment downstream, which is what makes the whole leg
    /// recordable, and the fragment is gone rather than left beside it as a
    /// second thing someone could pick by mistake.
    /// </para>
    ///
    /// <para>
    /// <b>It took until #2173 for that to be true of both effects.</b> One
    /// ingested event fans out into two: a highlight, timed at the push since
    /// spec 025, and a variable, timed at the *value write* — a prefix ending
    /// before an outbox relay, a broker hop and a context boundary that #2072
    /// measured at 555 ms and 758 ms. So this segment carried two spans under
    /// one name, and the shorter one was the reason a 200 ms budget could be
    /// breached threefold without the series saying so. Both now stop at the
    /// push.
    /// </para>
    ///
    /// <para>
    /// <b>A reading from before 2026-09-11 is not comparable with one after.</b>
    /// The step is the instrument lengthening, not the system slowing. There is
    /// no retained series to annotate — the only sink is the dev/CI dashboard
    /// and it does not outlive its process (ADR-0118) — so this paragraph is
    /// where that is recorded.
    /// </para>
    /// </summary>
    public static readonly LatencySegment EventToOverlayState =
        new("event-to-overlay-state", "event-to-overlay-state", 200, isWholeLeg: true);

    /// <summary>
    /// The whole `overlay composite + render` leg (spec 040, ADR-0015 ≤ 50 ms):
    /// an overlay's state changing through to the browser having painted it.
    ///
    /// <para>
    /// A whole leg, unusually. The kiosk can observe both ends — it sets the
    /// state and it paints the result — so nothing is missing and the budget
    /// applies directly.
    /// </para>
    /// </summary>
    public static readonly LatencySegment KioskOverlayDraw =
        new("kiosk-overlay-draw", "overlay-composite-render", 50, isWholeLeg: true);

    /// <summary>
    /// A <b>fragment</b> of the `SFU → kiosk decode` leg (spec 040, ADR-0015
    /// ≤ 120 ms): the first packet of a frame arriving through to that frame
    /// being decoded.
    ///
    /// <para>
    /// <b>Not the leg, and <see cref="IsWholeLeg"/> says so.</b> The budget
    /// spans <em>SFU sends → kiosk has decoded</em>, and a browser cannot see
    /// the sending end.
    /// </para>
    ///
    /// <para>
    /// <b>This used to say the shared clock did not exist.</b> It does now:
    /// one SFU serves every tile of a wall and its RTCP sender reports carry
    /// one clock (ADR-0128, spec 045). The leg still does not close, for a
    /// different reason — Chromium exposes no per-frame send-to-arrival
    /// mapping, so the far end can only be <em>estimated</em>
    /// (<c>RTT/2 + buffer + decode</c>), and raising this to a whole leg on an
    /// estimate would be the rounding up §IV forbids.
    /// </para>
    ///
    /// <para>
    /// The available alternatives are worse rather than better.
    /// <c>jitterBufferDelay</c> measures how long frames wait to be played out
    /// — that is the presentation buffer, a <em>different</em> leg, and
    /// recording it here would attribute one leg's time to another.
    /// <c>totalDecodeTime</c> alone is codec work at single-digit milliseconds
    /// and would report magnificently against 120 ms while meaning nothing.
    /// </para>
    ///
    /// <para>
    /// So this records the honest fragment and flags it. Constitution §IV
    /// records the leg as measured <em>in part</em> rather than rounding up
    /// (ADR-0122).
    /// </para>
    /// </summary>
    public static readonly LatencySegment KioskReceiveToDecoded =
        new("kiosk-receive-to-decoded", "sfu-to-kiosk-decode", 120, isWholeLeg: false);

    /// <summary>
    /// The whole `presentation buffer` leg (spec 045, ADR-0015 ≤ 200 ms): the
    /// delay a kiosk deliberately adds to a tile so the wall shows one instant.
    ///
    /// <para>
    /// <b>A whole leg, and unusually so.</b> The kiosk both <em>causes</em> this
    /// delay and <em>observes</em> it, so nothing is missing from the figure and
    /// the budget applies directly — unlike
    /// <see cref="KioskReceiveToDecoded"/>, whose far end is on another machine.
    /// </para>
    ///
    /// <para>
    /// <b>Note what this resolves.</b>
    /// <see cref="KioskReceiveToDecoded"/> says <c>jitterBufferDelay</c> is
    /// "the presentation buffer, a <em>different</em> leg, and recording it
    /// here would attribute one leg's time to another". This is that leg, and
    /// this is where that time belongs.
    /// </para>
    ///
    /// <para>
    /// <b>The achieved figure, never the setpoint.</b> A kiosk asks for a
    /// playout target it cannot read back, so what was requested and what
    /// happened are two different numbers. Only the second is a measurement
    /// (spec 045 FR-007); recording the first would report a perfect score
    /// every time.
    /// </para>
    /// </summary>
    public static readonly LatencySegment PresentationBuffer =
        new("kiosk-presentation-buffer", "presentation-buffer", 200, isWholeLeg: true);
}
