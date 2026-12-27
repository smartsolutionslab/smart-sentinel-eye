# Feature Specification: A superseded archive leaves the overlay in the reverse index

**Feature Branch**: `fix/3317-reverse-index-revision`

**Created**: 2026-12-14

**Status**: Ready for plan. No `[NEEDS CLARIFICATION]` markers remain. Assumptions are marked **A1–A4**; accepted residual risks
**R1–R3**.
[amended 2026-12-27, owner decision, issue 3424] R1–R3 are closed. Each publication of a chain carries its own number,
which never repeats (`Publication` on both events and on the published listing); the index orders by it instead of by
the revision number. FR-001 to FR-003, FR-005 and A2 read accordingly: "revision" there is now the publication.

**Issue**: #3317. **Lane**: autonomous (ADR-0144), `agent:ready`.

**Input**: "SystemVariables: OverlayRevisionArchivedV1 removes the overlay from the reverse index regardless of revision" (#3317).

**Governing decisions**: ADR-0088 (one RabbitMQ queue per consuming context *per event type*, so `OverlayRevisionArchivedV1` and
`OverlayRevisionPublishedV3` reach system-variables on two queues with no order between them). ADR-0124 (one listener per queue unless a
context opts in; system-variables does not, so order holds *within* each queue). ADR-0185 (both events are durable outbox types: a broker
outage delays an envelope and cannot drop it, and crash recovery re-sends one, `docs/adr/0185-…:92`, `:258`). ADR-0073 and ADR-0040 (the
contract is versioned and carries primitives; it is not changed). ADR-0036 (smallest change). ADR-0139 and ADR-0144 (red first).
Precedent: **spec 498** fixed the kiosk side of the same reordering with the same rule (`useOverlayHubHandlers.ts:133`, `:143-144`) and
rejected the "lower than" rule for the reason given in claim 12 below. Spec 515 and spec 519 record that nothing orders the two events.

**No new ADR is needed.** The consumer is made tolerant of a reordering the existing decisions already permit. **No contract change**:
`OverlayRevisionArchivedV1` already carries `int RevisionNumber` (`src/Shared.Contracts/OverlayDesigner/OverlayRevisionArchivedV1.cs`,
filled at `OverlayRevisionArchivedDomainEventHandler.cs:27-28`). **No constitution change.**

**Latency budget (§IV): leg touched: Event → overlay state (≤ 200 ms).** The reverse index decides which overlays a variable change fans
out to (`VariableValueChangedDomainEventHandler.cs:47`). On the failing interleaving that leg never completes for the affected overlay:
no `ResolvedOverlayTextChangedV3` is published for it until the next publish or a restart. The fix leaves the read path
(`LookupOverlays`, `LookupLabelTexts`, lock-free) untouched. The two lifecycle handlers gain one O(1) dictionary read or write inside the
lock they already take, and an ignored archive skips today's walk over every variable name. Costed in `plan.md`, *Latency*.

## The issue's claims, checked (`origin/develop` at `cff98b38`, by reading; nothing run)

| # | Claim in #3317 | Verdict | Evidence |
|---|---|---|---|
| 1 | `RemoveOverlay` ignores the `RevisionNumber` on the archive event | **True** | `InMemoryReverseIndex.cs:43-51` takes the identifier only. `OverlayRevisionArchivedV1Handler.cs:22` passes `message.Overlay` and nothing else. |
| 2 | Publishing N+1 raises `Archived(N)` then `Published(N+1)` | **True**, in one transaction with one instant | `Overlay.cs:168-175`. Both events take the same `now` (`:166`). |
| 3 | The two types travel on separate queues, so order is not guaranteed | **True** | `WolverineDefaults.cs:121-124` names one listener queue per event type (`system-variables.<FullName>`). `SystemVariablesInfrastructureModule.cs:64-73` passes no `listenerCount`, so each queue has one listener (`WolverineDefaults.cs:53`, `:139-142`), and the two listeners drain independently. On the sending side both types are durable outbox types with their own sender (`OverlayDesignerInfrastructureModule.cs:55-58`). |
| 4 | "If Archived is handled second (a retry makes this certain)" | **Mechanism true; "certain" overstated** | The system-variables handler is in-memory and has no failure path that a retry would follow. What delays one copy is upstream. A broker outage holds a durable envelope until sending recovers, and crash recovery re-sends an envelope already delivered (ADR-0185 `:92`, `:258`): a *late copy*. That makes the bad order likely for that event, not certain. Two more paths need no retry at all: the two queues drained concurrently, and a backlog drained when system-variables restarts. |
| 5 | It wipes the newly published overlay | **True** | `RemoveOverlayInternal` removes the overlay from every name's set (`:48`, `:79-91`), and its cached texts are dropped (`:49`). |
| 6 | ... and marks it touched | **True** | `:47`. |
| 7 | ... so the startup seed will not restore it | **True, but not the operative reason** | `TrySeedOverlayReferences` refuses a touched overlay (`:58-61`). But the seed runs until its first successful listing and then stops (`ReverseIndexSeederHostedService.cs:64-69`). Once it has succeeded, nothing would restore the overlay, touched or not. The mark matters only while the seed is still retrying (overlay-designer unreachable at start). A restart **does** restore it: the touched set lives only as long as the process (`InMemoryReverseIndex.cs:25-30`), and the new seed lists the overlay as Published. |
| 8 | No live text pushes reach that overlay | **True** | The fan-out iterates `LookupOverlays` (`VariableValueChangedDomainEventHandler.cs:47-52`); the overlay is absent, so no `ResolvedOverlayTextChangedV3` is published for it. A variable archive fans out the same way (`VariableArchivedDomainEventHandler.cs:39`). |
| 9 | Its snapshot returns 404 | **True** | `GetOverlaySnapshotQueryHandler.cs:27-31` returns `OVERLAY_NOT_IN_REVERSE_INDEX`, mapped to `HttpStatusCode.NotFound` (`GetOverlaySnapshotErrors.cs:19-23`), on `GET /system-variables/-/snapshot?overlayIdentifier=…`. |
| 10 | ... until the next publish or a restart | **True** | The next `Published` re-upserts (`InMemoryReverseIndex.cs:33-41`); a restart reseeds (row 7). |
| 11 | How often the order flips is plausible, not observed | **Still not observed for this consumer** | The same two-queue reordering of these two events was established on LayoutComposition's consumer by elimination from CI traces: six failed attempts across five runs (spec 498, *Root cause* 1-4). The system-variables handlers await nothing, so their race window is narrower. Frequency here is unmeasured (**A4**). |
| 12 | Suggested fix: store the published revision; ignore an `Archived` for a *lower* revision and a `Published` *older* than the stored one | **Half adopted** | Storing the revision: yes. Ordering by revision number: **no**, because revision numbers are not ordered by publish time. `BranchDraft` numbers a draft `MaxRevisionNumber().Next()` (`Overlay.cs:129`) and is allowed beside a Published revision while another draft is open (`BranchDraftRevisionCommandHandler.cs:60-68` refuses only when nothing is Published). `Revert` keeps the number and raises `Archived(N)` (`Overlay.cs:184-192`). So `Published(3)` followed by `Published(2)` is a legal in-order sequence (management-web records the two-open-drafts path, `chainView.ts:34`). "Ignore a `Published` older than the stored one" would then drop revision 2's genuine publish, and "ignore an `Archived` lower than the stored one", with the highest revision stored, would hide revision 2's later genuine archive. The correct rule is equality: every `Archived(n)` names a revision that was Published when it was raised, so it is genuine exactly when `n` is the revision the index holds. Spec 498 FR-002 reached the same conclusion. |

**Verdict: the defect is real and reachable.** Rows 4 and 7 are corrected: no retry is needed to produce the order, and the touched
mark is not what stops recovery once the seed has completed.

## User Scenarios & Testing

### User Story 1 — A republished overlay keeps receiving live text, whatever order its two events are handled in (Priority: P1)

An operator republishes an overlay that a wall shows. system-variables keeps the overlay in its reverse index at the new revision, so
variable changes keep reaching it and its snapshot keeps answering, whether the superseded revision's archive is handled before or after
the new revision's publish, and also when a late copy of that archive arrives afterwards.

**Why this priority**: it is the whole defect. One story, one slice.

**Independent test**: unit tests drive the two real handlers over the shipped `InMemoryReverseIndex` in
`tests/SystemVariables.Infrastructure.Tests` (`plan.md`, *Tests*). End to end (phase 5): on the Aspire stack, a captured copy of
`Archived(O, 1)` is delivered to system-variables after `Published(O, 2)` was handled. The snapshot of O must answer 200 with revision 2's
text, and a value change must push to O.

**Acceptance scenarios**

```gherkin
Scenario: the superseded revision's archive is handled after the new revision's publish (the defect)
  Given overlay O is indexed at revision 1 with a label referencing {{oee}}
  When system-variables handles OverlayRevisionPublishedV3 for O revision 2 with a label referencing {{oee}}
  And then handles OverlayRevisionArchivedV1 for O revision 1
  Then O is still returned for the variable oee
  And O's cached label texts are revision 2's
  And GET /system-variables/-/snapshot?overlayIdentifier=O answers 200

Scenario: a late copy of an earlier archive arrives after the republish
  Given O was archived at revision 1 and then published as revision 2, in that order
  When a second copy of OverlayRevisionArchivedV1 for O revision 1 is handled
  Then O is still indexed with revision 2's label texts

Scenario: a lower-numbered draft is published over a higher revision and the archive is handled second
  Given O is indexed at revision 3
  When system-variables handles Published for O revision 1
  And then handles Archived for O revision 3
  Then O is indexed with revision 1's label texts

Scenario: the two events are handled in domain order (must not regress)
  Given O is indexed at revision 1
  When system-variables handles Archived for O revision 1 and then Published for O revision 2
  Then O is indexed with revision 2's label texts

Scenario: an archive of the revision the index holds removes the overlay (conflict: must not regress)
  Given O was indexed at revision 2 by a Published event
  When system-variables handles Archived for O revision 2
  Then O is returned for no variable and has no cached label texts
  And GET /system-variables/-/snapshot?overlayIdentifier=O answers 404 OVERLAY_NOT_IN_REVERSE_INDEX

Scenario: a lower-numbered revision published after a higher one is then archived (must not regress)
  Given system-variables handled Published for O revision 3 and then Published for O revision 1
  When it handles Archived for O revision 1
  Then O is removed from the index

Scenario: an archive of an overlay only the startup seed wrote removes it, whatever revision it names (must not regress)
  Given O was indexed by the startup seed and no event has touched it
  When system-variables handles Archived for O with any revision number
  Then O is removed from the index

Scenario: an archive of an overlay the index does not hold changes nothing else (bad-request analogue)
  Given the index holds no entry for overlay P
  When system-variables handles Archived for P revision 1
  Then no other overlay's entries change
  And a startup seed still retrying does not add P afterwards
```

*Auth*: N/A. The handlers consume broker deliveries inside system-variables. No endpoint, scope, fab routing or credential changes. The
snapshot endpoint's `sse.variables.read` requirement is untouched.

### Edge cases and their dispositions

- **A duplicate genuine archive.** The first copy removes the overlay; the second finds nothing and changes nothing. As today.
- **A duplicate publish.** An overwrite with the same texts and revision. Idempotent, as today.
- **`Archived(n)` handled before its own `Published(n)`** (separate queues). The archive finds a different revision held, or none, and
  `Published(n)` then indexes an overlay already archived. Today ends the same way, because the last publish wins. Not a regression;
  accepted, as in spec 498.
- **R1, a late copy of an older publish.** `Published(N)` handled after `Published(N+1)` gives the index N's texts, exactly as today, and
  now also records N. A later genuine `Archived(N+1)` is then ignored, so an archived overlay stays indexed with stale texts until the
  next publish or a restart. Today that archive would have removed it. This fails open (pushes for an overlay no wall shows as live, and
  a 200 snapshot instead of 404), and it needs both a late copy and a later archive. **Accepted risk**, the same disposition as spec 498's
  review item (e). Closing it needs an ordering key that revision numbers cannot supply (`plan.md`, *Rejected alternatives*).
- **R2, a revert and a republish of the same number.** `Revert(N)` raises `Archived(N)`; a later `Publish(N)` raises `Published(N)`.
  If that archive is handled after the publish, it names the held revision and removes a live overlay. As today, and not distinguishable
  by revision number. It needs an archive delayed past a whole operator command. **Accepted risk.**
- **R3, a republish split across a system-variables restart.** The previous process handled `Published(N+1)` and stopped before
  `Archived(N)`. In the new process `Archived(N)` either precedes the seed (it marks O touched and the seed refuses O) or follows it (a
  seeded entry carries no revision, so the archive removes O). As today. It needs a stop inside the milliseconds between the two
  deliveries, or a delayed send that outlives a restart. **Accepted risk, out of scope.** Closing it needs the seed to record the
  listing's `revisionNumber` (`PublishedOverlayDto.RevisionNumber`, `OverlayDto.cs`) and the touched mark to remember which revision an
  archive named.

## Requirements

- **FR-001** The reverse index MUST record, per overlay, the revision number of the `OverlayRevisionPublishedV3` that last wrote it, in
  arrival order and **not** the highest. A Published event MUST still be applied exactly as today: the last one handled wins, including a
  lower-numbered revision.
- **FR-002** An `OverlayRevisionArchivedV1` MUST NOT change the index when the index holds the overlay at a revision recorded by a
  Published event and the archive names a **different** revision.
- **FR-003** Every other archive MUST behave exactly as today. It removes the overlay's references and cached texts and marks it touched.
  This covers an archive naming the held revision, an archive of an overlay only the startup seed wrote, and an archive of an overlay the
  index does not hold. A removal also forgets the recorded revision.
- **FR-004** The comparison and the write MUST be atomic against the other lifecycle writes, inside the index's existing lock. The lookup
  path MUST take no new lock and do no new work.
- **FR-005** The startup seed (`ReverseIndexSeederHostedService`, `TrySeedOverlayReferences`) is unchanged. No contract, endpoint,
  migration, AppHost, LayoutComposition, OverlayDesigner or frontend change.
- **FR-006** An ignored archive MUST be logged at `Information` with the overlay and the revision the archive named, so an absorbed
  reordering is visible in the dashboard. Today's `Debug` line for a removal stays as it is.
- **FR-007** The red tests MUST be observed failing on an assertion, not on a compile error, before the fix. Their output is quoted
  verbatim in the PR (ADR-0139, ADR-0144).

### Key entities

- **Reverse-index entry** (Infrastructure, in memory): per overlay, the cached label texts, its membership in each variable name's set,
  and, new, the **revision recorded by the Published event that wrote it**. That revision is absent for an entry written only by the seed.
  Invariant: *a revision is recorded if and only if the overlay's current entry was written by a Published event.*

## Success criteria

- **SC-001** The red tests in `plan.md` (R1-R3, H1) fail on an assertion against the declarations commit, and pass after the fix. The
  guards (G1-G4, H2-H3) pass before and after. Every pre-existing test passes with only the mechanical call-site edits listed in
  `tasks.md` T001.
- **SC-002** Phase 5 on the Aspire stack. After a re-delivered `Archived(O, 1)` that follows `Published(O, 2)`, the snapshot of O answers
  200 with revision 2's resolved text. A value change logs `Pushed ResolvedOverlayTextChanged to 1 overlays`, and the new `Information`
  line for the ignored archive is present. The same procedure on `develop` answers 404 and pushes nothing for O (the counterfactual).
- **SC-003** On the same stack, a genuine archive of O's published revision still makes the snapshot answer 404.
- **SC-004** §IV: `NFR_VariableResolutionLatencyTests` passes on the branch, and its recorded figure is quoted in the verification note.

## Assumptions

- **A1** One listener per system-variables queue, verified by reading (claim 3). If system-variables ever opts into parallel listeners
  (ADR-0124), order *between* two publishes is lost too, and R1 widens. ADR-0124 already makes an opt-in argue order-independence.
- **A2** An entry written by the seed carries no revision, so an archive removes it whatever it names (FR-003). This is a deliberate
  choice that keeps the seed unchanged (R3).
- **A3** Wolverine's listeners begin draining before the seed applies its first listing. Not measured. This decides only which half of
  R3 occurs.
- **A4** How often the two events reorder at system-variables is unmeasured (claim 11).

## Out of scope

- R1-R3 above.
- Ordering integration events across queues: a change to ADR-0088 that would need an ADR, and is not needed here.
- Giving the Application-test double of `IReverseIndex` the revision rule. The rule is tested against the shipped index (`plan.md`,
  *Tests*).
