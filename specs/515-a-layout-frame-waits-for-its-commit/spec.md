# Feature Specification: A layout frame waits for its commit

**Feature Branch**: `fix/3307-layout-hub-frames-after-commit`

**Created**: 2026-12-13

**Status**: Ready for plan. No `[NEEDS CLARIFICATION]` markers remain. Assumptions are marked **A1–A4**.
**Revision 1 (2026-12-13)**: the fix (ce1b4f6e) made SC-002's guard fail on a freshly started stack. Cause diagnosed with
evidence in `plan.md`, *Revision 1*. FR-009 and SC-005 are added, and SC-002 now names the cold case.

**Issue**: #3307. **Lane**: autonomous (ADR-0144), `agent:ready`.

**Input**: "LayoutComposition: layout Published/Archived hub frames are sent before the commit, and are sent even when it fails"
(#3307).

**Governing decisions**: ADR-0088 as amended by spec 021 (a domain-event handler runs before its write is durable, *"acceptable only
while every such handler publishes and does nothing else"*, `docs/adr/0088-wolverine-defaults.md:98`), ADR-0185 (both integration
events are declared durable; a same-context handler's local copy stays in memory), ADR-0040 and ADR-0073 (domain events stay in-process;
integration events are the outbox-carried, versioned contract), ADR-0113 (Layer 1 `If-Match`, Layer 2 EF token, a lost race is a 409 and
is never retried), ADR-0152 (SignalR, `ILayoutLifecycleBroadcaster` is the send seam), ADR-0112 §3 (the frame is lean: a trigger to
re-read, not state), ADR-0153 (one `layout-composition` instance), ADR-0150 (tests wait for a condition), ADR-0139 and ADR-0144 (red
first).

**No new ADR is needed.** The fix makes the two layout handlers obey a rule ADR-0088 already states, using the relay
`WallSceneChangedV1Handler` already ships for walls. It adds no routing, durability or transport decision.

**Latency budget (§IV): N/A.** A layout Published/Archived frame follows an operator's HTTP command. It does not follow an event
arriving. Spec 003 classifies it as *"an operator-action latency (≤ 1 s), not the 800 ms event-to-overlay budget"*
(`specs/003-layout-composition/plan.md:75`), and `SignalRRevocationIntegrationTests.cs:30-37` repeats this. Its own SLO is spec 003
FR-011: ≤ 1 s at p95, measured from the archive command's completion. The hop this spec adds is costed in `plan.md`, *Latency*.

## The issue's premises, checked (`develop` at `71118f14`, by reading, nothing run)

| # | Premise | Verdict | Evidence |
|---|---|---|---|
| 1 | `LayoutRepository` dispatches domain events before `CommitAsync` | **True** | `LayoutRepository.cs:75-79` dispatches; `:82` commits. The comment at `:66-74` says "every handler on this path publishes and does nothing else". That is false for exactly these two handlers. |
| 2 | Both domain-event handlers call the singleton broadcaster directly | **True** | `LayoutRevisionPublishedDomainEventHandler.cs:51`, `LayoutRevisionArchivedDomainEventHandler.cs:36`. Registered as a singleton (`LayoutCompositionInfrastructureModule.cs:103`). `SignalRLayoutLifecycleBroadcaster` sends to the fab group at once through `IHubContext`, so the frame leaves during dispatch. |
| 3 | `LayoutRevisionPublishedV2` / `LayoutRevisionArchivedV1` go through the outbox | **True, and durably** | Published through `IEventBus` = `OutboxEventBus`. The endpoint calls the handler from DI, not from Wolverine (`LayoutEndpoints.Commands.cs:106`), so the publish is captured in `IDbContextOutbox` and released by `SaveChangesAndFlushMessagesAsync` (`OutboxTransactionalCommit.cs`). Both types are declared in `durableOutboxMessageTypes` (`LayoutCompositionInfrastructureModule.cs:63-67`), so the envelope row is written inside the same transaction (ADR-0185). |
| 4 | `WallSceneChangedV1Handler` is the precedent | **True** | A Wolverine subscriber in `LayoutComposition.Application`. `WolverineDefaults` discovers it by scanning the Application assembly, and it is registered at `LayoutCompositionInfrastructureModule.cs:182`. It runs in the `layout-composition` process, the same one that maps `/hubs/layouts` (`Api/Program.cs:54`), and there is one instance (ADR-0153). **Queue**: `ConventionalLocalRoutingIsAdditive` (`WolverineDefaults.cs:117`) gives a type with a local handler two routes: an in-process local queue (`BufferedInMemory`) and the RabbitMQ exchange. `DurableOutboxRoutingTests.cs:137-160` characterise both routes for a declared type. The local envelope is held by the outbox until the flush that follows the commit, which is why the relay is post-commit. Spec 296 observed this path end to end (`verification.md:251-252`). **Not established**: whether the broker copy also lands on a `layout-composition.<type>` listener queue and runs the handler a second time (**A2**). |
| 5 | Moving the broadcast changes ordering or latency for kiosks | **Partly, harmlessly** | (a) The frame now follows the commit, which is the fix. (b) For one publish, `Archived(prior)` and `Published(new)` travel on two local queues, so their relative order is no longer guaranteed. No consumer depends on it: the picker refetches on either frame (`PickerPage.tsx:27-35`), and a cell leaves on any `Archived` frame for its layout (`LayoutGrid.tsx:96-100`). (c) The frame may now arrive after the HTTP response; FR-011 measures from the command's completion anyway. §IV: N/A (header). |
| 6 | Nothing else consumes the two domain events | **True** | Only these two handlers are registered for them (`LayoutCompositionInfrastructureModule.cs:84-85`). Outside tests, the integration events are consumed only by AuditObservability (`IntegrationEventAuditHandler.cs:46-47`), which this spec does not change. |
| 7 | The integration events carry what the frame needs | **True** | Published frame: fab, layout, revision, name, publishedAt. V2 carries `Layout`, `RevisionNumber`, `Name`, `PublishedAt` and `Metadata.Fab`. Archived frame: fab, layout, revision, archivedAt. ArchivedV1 carries all of them. `Metadata.Fab` is `string?` on the wire, but these handlers always stamp it (pinned by the #2071 tests). **No contract change.** |
| 8 | Two publishes with the same `If-Match`: both broadcast, one gets a 409 | **True** | Both requests read version N, so both pass Layer 1 (`PublishRevisionCommandHandler.cs:33`). Both mutate and dispatch, and both send their frames. Layer 2 (`AggregateVersionInterceptor` + the `layouts.version` token) rejects the slower one with `DbUpdateConcurrencyException`, which becomes `409 AGGREGATE_VERSION_STALE` (`ConcurrencyConflictExceptionHandler.cs`). Its frames are already out. The success path has the same flaw: the frame precedes the commit, so a refetch it triggers can read the pre-commit row. **The worst harm is a lost archive or revert**: its `Archived` frame sends every cell showing that layout back to the picker (`LayoutGrid.tsx:96-100`) while the layout stays Published. |

## User Scenarios & Testing

### User Story 1 — A kiosk is told about a layout change only once that change is real (Priority: P1)

A kiosk receives a `LayoutRevisionPublished` or `LayoutRevisionArchived` frame only after the write it announces has committed, and
never for a write that failed. Any re-read the frame triggers sees the committed state.

**Why this priority**: this is the whole defect. One story, one slice.

**Independent test**: on the Aspire stack, a test holds the `layouts` row lock from its own transaction while a real publish or archive
request reaches its commit. While the lock is held, no frame arrives for that layout. When the lock is released, the frame arrives, or,
when the test commits a version bump first, the request answers 409 and no frame ever arrives. Plan, *Tests* I1-I3. Unit tests cover the
same claims without Docker: R1-R7 there.

**Acceptance scenarios**

```gherkin
Scenario: a publish's frames follow its commit (happy path, ordering)
  Given layout L in fab munich with revision 1 Published and revision 2 Draft
  And a kiosk connected to /hubs/layouts holding fab munich
  And the commit of a publish of revision 2 is held at the database
  Then no LayoutRevisionPublished or LayoutRevisionArchived frame for L arrives while it is held
  When the commit completes
  Then the request answers 200
  And the kiosk receives LayoutRevisionArchived(L, 1) and LayoutRevisionPublished(L, 2), in either order
  And a GET of L issued on receipt of the Published frame shows revision 2 Published and revision 1 Archived

Scenario: a publish that loses the version race sends nothing (conflict)
  Given two writers act on L at version N
  And the other writer's change commits while this publish waits on its own commit
  When the publish's commit is rejected by the EF concurrency token
  Then the request answers 409 AGGREGATE_VERSION_STALE
  And the kiosk receives no frame for L

Scenario: an archive that loses the version race leaves the wall alone (conflict, the issue's harm)
  Given revision 1 of L is Published and shown on a cell kiosk
  And the other writer's change commits while this archive waits on its own commit
  When the archive's commit is rejected
  Then the request answers 409 AGGREGATE_VERSION_STALE
  And the kiosk receives no LayoutRevisionArchived frame for L
  And L's revision 1 is still Published

Scenario: a stale If-Match changes nothing (bad request, unchanged)
  When a publish or archive carries an If-Match older than the chain's version
  Then the request answers 409 LAYOUT_REVISION_STALE before any mutation
  And no frame is sent, as today
  And a request with no If-Match answers 428, as today

Scenario: a relayed event with no fab is dropped, not broadcast widely (auth / fab scoping)
  Given a LayoutRevisionPublishedV2 or LayoutRevisionArchivedV1 whose Metadata.Fab is empty
  When LayoutComposition handles it
  Then no frame is sent to any group
  And a Warning naming the layout and revision is logged
```

*Auth*: the hub's authorization is unchanged. A frame still goes only to the fab group the event names (ADR-0152, spec 017 FR-008).
No endpoint, scope or token handling is touched.

### Edge cases (decided)

- **Crash between the commit and the local dispatch.** The local copy is in memory (ADR-0185) and is lost. The frame still
  arrives: this context's own listener relays the durable broker copy from the outbox once the process is back, and that copy is
  the second delivery #3401 records. Frames are best-effort either way; the kiosk's reconnect-and-reconcile path is the safety net
  (spec 003 FR-012). Before this fix a frame could announce a write that never happened, which is worse than missing one that did.
- **Revert.** `Layout.Revert` raises `LayoutRevisionArchivedDomainEvent`, so a revert is fixed by the same change, with no extra code.
  The adversary covers it (tasks T009a).
- **Archiving an already-Archived revision or a Draft** raises no event (`Layout.cs:261-280`), so no frame is sent, as today.
- **Frame order within one publish**: not guaranteed after the change (premise 5b). Decided harmless, because both frames are re-read
  triggers carrying no state (ADR-0112 §3).
- **A duplicate frame** (A2): every current consumer acts idempotently on a repeated frame: a second refetch, or a second navigation to
  the page it is already on. Recorded and counted in the PR, not gated (FR-007).
- **The first frame after a restart** (Revision 1). Wolverine builds a handler chain the first time a message of its type is
  handled, and the first build in a process pays the C# compiler's cold start. Without FR-009, the first layout frame after a
  restart arrived 1.1-5.2 s after the archive, against FR-011's 1 s. Decided: the two relay chains are built during start-up
  (FR-009). Start-up becomes longer by the build's duration (2.1-3.0 s measured), and that duration is logged.

## Requirements

- **FR-001** No `LayoutRevisionPublished` or `LayoutRevisionArchived` hub frame is sent before the transaction that writes the
  announced change has committed.
- **FR-002** No such frame is sent for a write whose commit fails, whether from a concurrency conflict, a cancellation or any other
  exception.
- **FR-003** The frames are sent by Wolverine subscribers to `LayoutRevisionPublishedV2` and `LayoutRevisionArchivedV1` in
  LayoutComposition, the same relay shape as `WallSceneChangedV1Handler`. The two domain-event handlers publish the integration event
  and do nothing else.
- **FR-004** The frames' wire shape, hub method names, fab-group addressing and best-effort failure handling are unchanged. The
  notification is built from the integration event: fab from `Metadata.Fab`, then layout, revision, name and timestamp.
- **FR-005** An integration event with an empty `Metadata.Fab` is not broadcast. It is logged at Warning with the layout and revision,
  as `WallSceneChangedV1Handler` does for walls.
- **FR-006** No change to `Shared.Contracts`, `durableOutboxMessageTypes`, `WolverineDefaults`, the hub, the broadcaster, the
  `Layout` aggregate, the command handlers, the endpoints, the AppHost, or any frontend.
- **FR-007** The number of frames a kiosk receives for one committed publish is recorded in the PR body from I1's output. More than
  one per frame type is not a failure of this spec; it becomes a follow-up issue (A2).
- **FR-008** Every new-behaviour test is observed failing on unfixed code, and the failure is quoted in the PR (ADR-0139). Each fix
  commit builds on its own and touches no test file.
- **FR-009** (Revision 1) LayoutComposition builds the Wolverine handler chains of `LayoutRevisionPublishedV2` and
  `LayoutRevisionArchivedV1` while it starts, before it accepts HTTP requests. The first frame after a restart does not wait on
  code generation. Each build's duration is logged once at Information. Wolverine's `TypeLoadMode`, `WolverineDefaults` and every
  other context are unchanged (FR-006 still holds).

## Success criteria

- **SC-001** The red tests in `plan.md`, *Tests* fail on `develop` for the stated reasons and pass after the fix. The guards pass both
  before and after.
- **SC-002** `SignalRRevocationIntegrationTests` (archive→push ≤ 1000 ms) and `LayoutLifecycleIntegrationTests` (create+publish
  ≤ 500 ms) pass **unmodified**, and the PR quotes the archive→push figure the former prints. **Revision 1**: this includes the
  cold case, where the guard runs alone on a freshly started stack so that its archive is the process's first relayed message.
  The PR quotes that figure from at least three fresh stacks.
- **SC-003** Counterfactual: restoring the broadcaster dependency and its `PublishedAsync` call in the domain-event handler turns R1,
  R3 and I1 red again.
- **SC-004** `dotnet build -c Release` is clean. LayoutComposition Application coverage stays ≥ 80 % (ADR-0065).
- **SC-005** (Revision 1) The PR quotes the start-up build durations that FR-009's log line reports. It also shows that
  layout-composition did not start serving before the build finished.

## Assumptions

- **A1** Wolverine releases a non-durable envelope (the local queue) from an `IDbContextOutbox` only at
  `SaveChangesAndFlushMessagesAsync`'s flush, after the commit, and discards it when `SaveChanges` throws. The wall relay relies on this
  and spec 296 observed it. For these two types it is **proven by I1-I3, not assumed**: if I2 or I3 still sees a frame after the fix,
  stop and report.
- **A2** With additive local routing, the broker copy may also reach a `layout-composition.<type>` listener queue, so the subscriber
  would run twice per event. This was not established from the pinned Wolverine 6.60.0, and it already holds for walls if it holds at
  all. I1 records the count (FR-007).
- **A3** The deterministic stand-in for "the other operator's commit" is a direct `UPDATE layouts SET version = version + 1` from
  the test's own transaction, which is what `AggregateVersionInterceptor` does for a winning writer. Two real concurrent HTTP publishes
  are not deterministic, and with A2 they could not tell a leaked frame from a duplicated one.
- **A4** Board membership of #3307 on Project #13 could not be read: this agent's token lacks `read:project`. The orchestrator's
  selection from the board stands in for it, as in specs 504 and 509.

## Out of scope (recorded, not fixed)

- **ADR-0185 states a now-stale fact.** `:300` says no listed durable type other than `WebhookClientRaceDisableFailed` has a
  same-context handler. After this spec, two more do. The decision itself is unchanged. **Follow-up** (doc-only; the lane may not edit
  ADRs).
- **Double delivery to same-context relays** (A2), walls included. **Established**: I1 counted Published=2 and Archived=2, and the
  diagnosis probe saw two frames per event on one connection for walls too. **Follow-up is due.**
- **Every other Wolverine chain is still built on first use** (Revision 1). That covers every context, and in this context the
  §IV-path relays (`OverlayHighlightRequestedV1`, `ResolvedOverlayTextChangedV3`, the overlay revision relays). FR-009 moves only
  the compiler's cold start in this process. The alternatives are a warm-up per context, a warm-up of every chain in
  `WolverineDefaults`, and `TypeLoadMode.Static` with pre-generated code. Choosing among them is a solution-wide decision.
  **Follow-up for a human, ADR-shaped**; the lane may not make it. It is also the likeliest named mechanism for spec 023's
  unexplained "about 5 s per new message type on a cold stack". This is a candidate, not verified; `plan.md`, *Revision 1* names
  the instrument.
- **A cell kiosk leaves a layout that is still live when a newer revision is published.** `LayoutGrid.tsx:96-100` acts on any
  `Archived` frame for its layout, including the implicit archive of the prior revision, while FR-004 of spec 003 says the layout
  "remains live". Pre-existing and frontend; its intent was not checked here. **Candidate follow-up**.
- **Other pre-commit side effects in domain-event handlers.** `VariableValueChangedDomainEventHandler` and
  `VariableArchivedDomainEventHandler` (SystemVariables) take `IOverlayTextVersions` alongside `IEventBus`. Whether that store writes
  outside the caller's transaction was **not checked**. It deserves the same reading against ADR-0088's rule. **Candidate follow-up.**
