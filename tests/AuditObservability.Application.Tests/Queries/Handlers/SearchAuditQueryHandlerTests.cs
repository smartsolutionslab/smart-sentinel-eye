using SmartSentinelEye.AuditObservability.Application.Queries;
using SmartSentinelEye.AuditObservability.Application.Queries.Handlers;
using SmartSentinelEye.AuditObservability.Application.Tests.Fakes;
using SmartSentinelEye.AuditObservability.Application.Tests.TestData;
using SmartSentinelEye.AuditObservability.Domain.AuditEvent;
using AuditEventEntity = SmartSentinelEye.AuditObservability.Domain.AuditEvent.AuditEvent;

namespace SmartSentinelEye.AuditObservability.Application.Tests.Queries.Handlers;

public class SearchAuditQueryHandlerTests
{
    private static SearchAuditQuery DefaultQuery(
        string? fab = "munich",
        string[]? callerFabs = null,
        string? actorUsername = null,
        string? eventKind = null,
        string? cursor = null,
        int pageSize = 50) =>
        new(fab, callerFabs ?? ["munich"], null, actorUsername, eventKind, null, null, null, null, pageSize, cursor);

    [Fact]
    public async Task Returns_rows_filtered_by_fab_in_descending_OccurredAt_order()
    {
        var baseTime = DateTimeOffset.Parse("2026-05-29T08:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
        var older = new AuditEventBuilder()
            .WithOccurredAt(baseTime).WithFab("munich").Build();
        var newer = new AuditEventBuilder()
            .WithOccurredAt(baseTime.AddMinutes(5)).WithFab("munich").Build();
        var wrongFab = new AuditEventBuilder()
            .WithOccurredAt(baseTime.AddMinutes(10)).WithFab("berlin").Build();

        SearchAuditQueryHandler handler = new(new TestAuditEventQuerySource([older, newer, wrongFab]));

        var result = await handler.HandleAsync(DefaultQuery(), default);

        result.IsSuccess.ShouldBeTrue();
        result.Value.Rows.Count.ShouldBe(2);
        result.Value.Rows[0].OccurredAt.ShouldBe(newer.OccurredAt);
        result.Value.Rows[1].OccurredAt.ShouldBe(older.OccurredAt);
    }

    [Fact]
    public async Task Without_fab_uses_the_caller_fab_set()
    {
        var munich = new AuditEventBuilder().WithFab("munich").Build();
        var berlin = new AuditEventBuilder().WithFab("berlin").Build();

        SearchAuditQueryHandler handler = new(new TestAuditEventQuerySource([munich, berlin]));

        var result = await handler.HandleAsync(
            DefaultQuery(fab: null, callerFabs: ["munich"]), default);

        result.IsSuccess.ShouldBeTrue();
        result.Value.Rows.Count.ShouldBe(1);
        result.Value.Rows[0].Fab.ShouldBe("munich");
    }

    /// <summary>
    /// This assertion is the inverse of what it used to be, deliberately.
    ///
    /// <para>
    /// A cross-fab row carries no fab, so it is not another fab's business to
    /// withhold — but the filter required <c>Fab != null</c>, which made those
    /// rows readable only by a caller belonging to no fab. Since every real
    /// operator belongs to one, that whole class of row was invisible to
    /// everybody (#1300).
    /// </para>
    ///
    /// <para>
    /// The class is smaller than the enumeration this comment used to carry.
    /// Camera events already stamped the fab before this; variable events do
    /// now (#2068), and layout events (#2071). What legitimately publishes
    /// without one is overlay events, whose domain events carry no fab at all
    /// (ADR-0115), and retention, which spans fabs. A stream-health event's
    /// fab is nullable and may still arrive null (#2076).
    /// </para>
    /// </summary>
    [Fact]
    public async Task A_caller_with_fabs_sees_not_applicable_rows_alongside_their_own_but_not_unresolved_ones()
    {
        var munich = new AuditEventBuilder().WithFab("munich").Build();
        var berlin = new AuditEventBuilder().WithFab("berlin").Build();
        var unresolved = new AuditEventBuilder().WithFab(null).Build();
        var notApplicable = new AuditEventBuilder().WithFab(null).WithFabScope(FabScope.Neutral).Build();

        SearchAuditQueryHandler handler = new(
            new TestAuditEventQuerySource([munich, berlin, unresolved, notApplicable]));

        var result = await handler.HandleAsync(
            DefaultQuery(fab: null, callerFabs: ["munich"]), default);

        result.Value.Rows.Select(row => row.AuditIdentifier)
            .ShouldBe([munich.Id.Value, notApplicable.Id.Value], ignoreOrder: true);
    }

    [Fact]
    public async Task Naming_a_fab_excludes_a_row_whose_fab_was_never_resolved()
    {
        // Asking for one fab is a narrower question than "what may I see": a
        // row whose fab nobody resolved is not an answer to it. A fab-neutral
        // (NotApplicable) row is, as it is on the timeline (spec 396, R1).
        var munich = new AuditEventBuilder().WithFab("munich").Build();
        var unscoped = new AuditEventBuilder().WithFab(null).Build();

        SearchAuditQueryHandler handler = new(new TestAuditEventQuerySource([munich, unscoped]));

        var result = await handler.HandleAsync(
            DefaultQuery(fab: "munich", callerFabs: ["munich"]), default);

        result.Value.Rows.Count.ShouldBe(1);
        result.Value.Rows[0].Fab.ShouldBe("munich");
    }

    [Fact]
    public async Task A_caller_with_no_fabs_sees_only_the_not_applicable_row()
    {
        var munich = new AuditEventBuilder().WithFab("munich").Build();
        var unscoped = new AuditEventBuilder().WithFab(null).Build();
        var notApplicable = new AuditEventBuilder().WithFab(null).WithFabScope(FabScope.Neutral).Build();

        SearchAuditQueryHandler handler = new(new TestAuditEventQuerySource([munich, unscoped, notApplicable]));

        var result = await handler.HandleAsync(
            DefaultQuery(fab: null, callerFabs: []), default);

        result.Value.Rows.Select(row => row.AuditIdentifier).ShouldBe([notApplicable.Id.Value]);
    }

    /// <summary>
    /// Spec 245 (#2530) US2, SC-6. Today <c>callerFabs.Select(FabIdentifier.From)</c>
    /// maps every claimed group in one expression, so a single malformed one
    /// (<c>Munich</c> — the grammar is lowercase-first, ADR-0044) throws
    /// <c>ArgumentException</c> and takes the whole search down for a caller
    /// who also holds a perfectly good fab (<c>munich</c>). After the fix, the
    /// malformed entry is skipped per-entry (<c>e9afe03e</c>, the rule five
    /// other contexts already apply) and costs only itself: the caller still
    /// sees their own fab's rows plus the fab-neutral ones (#1300). RED until
    /// the handler parses <c>callerFabs</c> per entry.
    /// </summary>
    [Fact]
    public async Task A_malformed_claimed_fab_costs_only_itself_and_still_scopes_the_caller()
    {
        var munich = new AuditEventBuilder().WithFab("munich").Build();
        var berlin = new AuditEventBuilder().WithFab("berlin").Build();
        var unresolved = new AuditEventBuilder().WithFab(null).Build();
        var notApplicable = new AuditEventBuilder().WithFab(null).WithFabScope(FabScope.Neutral).Build();

        SearchAuditQueryHandler handler = new(
            new TestAuditEventQuerySource([munich, berlin, unresolved, notApplicable]));

        var result = await handler.HandleAsync(
            DefaultQuery(fab: null, callerFabs: ["munich", "Munich"]), default);

        result.IsSuccess.ShouldBeTrue();
        result.Value.Rows.Select(row => row.AuditIdentifier)
            .ShouldBe([munich.Id.Value, notApplicable.Id.Value], ignoreOrder: true);
    }

    /// <summary>
    /// Spec 245 (#2530) US2, SC-7. When every claimed group is malformed, the
    /// per-entry skip (SC-6) leaves nothing usable — the same "no usable fab"
    /// bucket <see cref="A_caller_with_no_fabs_sees_only_the_not_applicable_row"/>
    /// pins for <c>CallerFabs = []</c>, and the two must agree (spec's
    /// "what wholly malformed means here"). The last assertion is what forbids
    /// "fixing" this by lowercasing the claim instead of skipping it: a
    /// normalised <c>Munich</c> would grant a fab the realm never actually
    /// assigned. RED until the handler parses <c>callerFabs</c> per entry.
    /// </summary>
    [Fact]
    public async Task A_wholly_malformed_claim_set_sees_only_the_not_applicable_row()
    {
        var munich = new AuditEventBuilder().WithFab("munich").Build();
        var unscoped = new AuditEventBuilder().WithFab(null).Build();
        var notApplicable = new AuditEventBuilder().WithFab(null).WithFabScope(FabScope.Neutral).Build();

        SearchAuditQueryHandler handler = new(new TestAuditEventQuerySource([munich, unscoped, notApplicable]));

        var result = await handler.HandleAsync(
            DefaultQuery(fab: null, callerFabs: ["Munich"]), default);

        result.IsSuccess.ShouldBeTrue();
        result.Value.Rows.Select(row => row.AuditIdentifier).ShouldBe([notApplicable.Id.Value]);
        result.Value.Rows.Select(row => row.Fab).ShouldNotContain("munich");
    }

    [Fact]
    public async Task Cursor_pagination_round_trips_without_overlap()
    {
        var baseTime = DateTimeOffset.Parse("2026-05-29T08:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
        List<AuditEventEntity> rows = [..
            Enumerable.Range(0, 5)
                .Select(i => new AuditEventBuilder()
                    .WithOccurredAt(baseTime.AddMinutes(i))
                    .WithEventIdentifier(Guid.CreateVersion7())
                    .Build())];

        SearchAuditQueryHandler handler = new(new TestAuditEventQuerySource(rows));

        var page1 = await handler.HandleAsync(DefaultQuery(pageSize: 2), default);
        page1.Value.Rows.Count.ShouldBe(2);
        page1.Value.NextCursor.ShouldNotBeNull();

        var page2 = await handler.HandleAsync(
            DefaultQuery(pageSize: 2, cursor: page1.Value.NextCursor), default);
        page2.Value.Rows.Count.ShouldBe(2);
        page2.Value.NextCursor.ShouldNotBeNull();

        var seen = page1.Value.Rows.Concat(page2.Value.Rows)
            .Select(r => r.AuditIdentifier);
        seen.Distinct().Count().ShouldBe(4);
    }

    [Fact]
    public async Task Empty_result_returns_an_empty_page_not_an_error()
    {
        SearchAuditQueryHandler handler = new(new TestAuditEventQuerySource([]));

        var result = await handler.HandleAsync(DefaultQuery(), default);

        result.IsSuccess.ShouldBeTrue();
        result.Value.Rows.ShouldBeEmpty();
        result.Value.NextCursor.ShouldBeNull();
    }

    [Fact]
    public async Task Rejects_a_cursor_whose_time_overflows()
    {
        // base64("99999999999999999999.<identifier>")
        const string overflowing = "OTk5OTk5OTk5OTk5OTk5OTk5OTkuMDAwMDAwMTMwMDAwNDAwMDgwMDAwMDAwMDAwMDAwMDA=";
        SearchAuditQueryHandler handler = new(new TestAuditEventQuerySource([]));

        var result = await handler.HandleAsync(DefaultQuery(cursor: overflowing), default);

        result.Error.ShouldBeOfType<SearchAuditError.InvalidCursor>();
    }

    [Fact]
    public async Task Rejects_an_unparseable_cursor()
    {
        SearchAuditQueryHandler handler = new(new TestAuditEventQuerySource([]));

        var result = await handler.HandleAsync(
            DefaultQuery(cursor: "this-is-not-a-cursor"), default);

        result.IsFailure.ShouldBeTrue();
        result.Error.ShouldBeOfType<SearchAuditError.InvalidCursor>();
    }

    [Fact]
    public async Task Rejects_pageSize_above_the_maximum()
    {
        SearchAuditQueryHandler handler = new(new TestAuditEventQuerySource([]));

        var result = await handler.HandleAsync(DefaultQuery(pageSize: 201), default);

        result.IsFailure.ShouldBeTrue();
        result.Error.ShouldBeOfType<SearchAuditError.PageSizeOutOfRange>();
    }

    [Fact]
    public async Task The_empty_actor_finds_what_nobody_did_themselves()
    {
        var byAPerson = new AuditEventBuilder().WithActor(Guid.CreateVersion7()).Build();
        var bySystem = new AuditEventBuilder().WithActor(Guid.Empty, username: null).Build();
        SearchAuditQueryHandler handler = new(new TestAuditEventQuerySource([byAPerson, bySystem]));

        var result = await handler.HandleAsync(DefaultQuery() with { Actor = Guid.Empty }, default);

        var row = result.Value.Rows.ShouldHaveSingleItem();
        row.AuditIdentifier.ShouldBe(bySystem.Id.Value);
        row.ActorIsSystem.ShouldBeTrue();
    }

    [Fact]
    public async Task Filter_by_actor_username_narrows_the_result()
    {
        var admin = new AuditEventBuilder()
            .WithActor(Guid.CreateVersion7(), username: "admin@munich.test").Build();
        var operatorRow = new AuditEventBuilder()
            .WithActor(Guid.CreateVersion7(), username: "op-3@munich.test").Build();

        SearchAuditQueryHandler handler = new(new TestAuditEventQuerySource([admin, operatorRow]));

        var result = await handler.HandleAsync(
            DefaultQuery(actorUsername: "admin@munich.test"), default);

        result.IsSuccess.ShouldBeTrue();
        result.Value.Rows.Count.ShouldBe(1);
        result.Value.Rows[0].ActorUsername.ShouldBe("admin@munich.test");
    }

    [Fact]
    public void A_search_window_given_with_an_offset_is_held_in_utc()
    {
        var berlin = new DateTimeOffset(2026, 5, 29, 10, 0, 0, TimeSpan.FromHours(2));

        var query = new SearchAuditQuery(
            null, ["munich"], null, null, null, null, null, berlin, berlin, 50, null);

        DateTimeOffset?[] bounds = [query.Since, query.Until];
        bounds.ShouldAllBe(bound => bound!.Value.Offset == TimeSpan.Zero && bound.Value == berlin);
    }
}
