# Implementation Plan: A superseded archive leaves the overlay in the reverse index

**Spec**: [spec.md](./spec.md) | **Tasks**: [tasks.md](./tasks.md) | **Issue**: #3317 | **Lane**: autonomous (ADR-0144)

## Summary

system-variables' `InMemoryReverseIndex` drops an overlay on any `OverlayRevisionArchivedV1`, whatever revision the event names. A
republish emits `Archived(prior)` and `Published(new)` on two independently drained queues (ADR-0088). When the archive is handled second,
or a late copy of it arrives (ADR-0185), the live overlay leaves the index. Variable changes stop reaching it and its snapshot answers 404
until the next publish or a restart.

**Fix**: the index records, per overlay, the revision of the Published event that last wrote it. An archive naming a **different**
revision changes nothing. Every other archive behaves as today. This is the rule the kiosk already ships for the same reordering
(spec 498).

## Constitution and ADR check

| Rule | Status |
|---|---|
| §II value objects | **Not engaged.** `IReverseIndex` (Application) and `InMemoryReverseIndex` (Infrastructure) are not domain models. The revision travels as `int`, mirroring the `Guid overlayIdentifier` beside it and the contract's `int RevisionNumber`. `OverlayRevisionNumber` exists, but in `src/OverlayDesigner/Domain/Overlay/OverlayRevisionNumber.cs`, which system-variables may not reference (§III). system-variables has no such type, and none is introduced. |
| §III bounded contexts | Respected. The revision arrives through `Shared.Contracts` only. No project reference changes. |
| §IV latency budget | Leg *Event → overlay state*. See *Latency*. |
| §VII observability | One new `Information` log line for an ignored archive (FR-006). |
| ADR-0088 / ADR-0124 / ADR-0185 | Respected. The consumer is made order-tolerant; nothing is asked of the transport. |
| ADR-0073 / ADR-0040 | **No contract change.** `OverlayRevisionArchivedV1.RevisionNumber` already exists. |
| ADR-0141 | No nullable parameter is added. `TryRemoveOverlay` returns `bool`, mirroring `TrySeedOverlayReferences` on the same interface. |
| ADR-0050 | `[LoggerMessage]` source-generated, in `src/SystemVariables/Application/Log.cs`. |
| ADR-0105 | No new argument guard is needed (`int` and `Guid` are values). Existing `Ensure.That(...)` calls stay. |
| House rule: handlers destructure | `OverlayRevisionArchivedV1Handler` now reads two fields, so it deconstructs: `var (overlay, revisionNumber, _, _, _) = message;` (`HandlerDeconstructionTests`). |
| ADR-0139 / ADR-0144 | Behaviour-changing, so **red**. Declarations land first so that red is an assertion (spec 500 T001 precedent). |
| New ADR needed? | **No.** |

## Where the change lives

Five production files, all in system-variables:

1. `src/SystemVariables/Application/Resolution/IReverseIndex.cs`
   - `void UpsertOverlayReferences(Guid overlayIdentifier, int revisionNumber, IReadOnlyList<string> labelTexts);`
   - `bool TryRemoveOverlay(Guid overlayIdentifier, int revisionNumber);` replaces `void RemoveOverlay(Guid overlayIdentifier)`.
     `OverlayRevisionArchivedV1Handler` is its only production caller.
   - `TrySeedOverlayReferences`, `LookupOverlays`, `LookupLabelTexts` and `AllOverlays` are unchanged.
   - XML docs for the two changed members state the contract in one or two sentences, with no spec numbers:
     - `UpsertOverlayReferences` records `revisionNumber` as the revision the overlay is held at.
     - `TryRemoveOverlay` removes the overlay unless the index holds it at a different revision recorded by a publish. That is a
       superseded revision's archive, which can arrive after its successor's publish. It returns `false` only in that case and then
       changes nothing; otherwise it removes and marks touched exactly as `RemoveOverlay` did, and returns `true`.

2. `src/SystemVariables/Infrastructure/Resolution/InMemoryReverseIndex.cs`
   - New field `ConcurrentDictionary<Guid, int> publishedRevisionByOverlay`, read and written **only under `gate`**. It is a
     `ConcurrentDictionary` to match its siblings, not for thread safety. One why-comment: an archive naming another revision is a
     superseded one, because its successor's publish travels on a separate queue (ADR-0088); entries the seed wrote have no revision.
   - `UpsertOverlayReferences`: under `gate`, as today (touched, `Write`), then `publishedRevisionByOverlay[overlay] = revisionNumber`.
     Last arrival wins, never the maximum.
   - `TryRemoveOverlay`: under `gate`. If `publishedRevisionByOverlay` holds a revision for the overlay that differs from
     `revisionNumber`, return `false` and change nothing. Otherwise do exactly what `RemoveOverlay` did today: touched,
     `RemoveOverlayInternal`, `labelsByOverlay.TryRemove`. Also `publishedRevisionByOverlay.TryRemove`, then return `true`.
   - `TrySeedOverlayReferences` and `Write` are unchanged. The seed writes only untouched overlays, and an untouched overlay never holds
     a revision, so the invariant holds: *a revision is recorded if and only if the overlay's current entry was written by a Published
     event*.

3. `src/SystemVariables/Application/EventHandlers/OverlayRevisionPublishedV3Handler.cs`: pass the already deconstructed
   `revisionNumber` to `UpsertOverlayReferences`. Nothing else changes.

4. `src/SystemVariables/Application/EventHandlers/OverlayRevisionArchivedV1Handler.cs`: deconstruct `(overlay, revisionNumber, _, _, _)`.
   If `TryRemoveOverlay(overlay, revisionNumber)` returns `false`, log the new line and return. Otherwise log
   `ReverseIndexDroppedOverlay(overlay)` as today. Trim the class `<summary>` to what stays true; it currently says the overlay is dropped
   unconditionally.

5. `src/SystemVariables/Application/Log.cs`: one new message, for example
   `[LoggerMessage(Level = LogLevel.Information, Message = "Reverse-index kept overlay {Overlay}: the archive names revision {Revision}, which a later publish superseded.")]`.

**Not touched**: `ReverseIndexSeederHostedService.cs`, every contract, every other context, AppHost, migrations, the frontend, the
integration shard filters.

### Why the rule lives in the index, under its lock

The two handlers run on two listeners at once (spec claim 3). A handler that read the held revision and then called a plain remove would
be check-then-act. `Published(N+1)` could land between the read and the remove, and the defect would return under exactly the
concurrency that causes it. The comparison and the write must share one critical section, and `gate` already serialises every lifecycle
write. Reads (`LookupOverlays`, `LookupLabelTexts`) never take `gate`, so they are unaffected.

### Rejected alternatives

- **"Ignore an archive lower than the stored revision"; "ignore a publish older than the stored one" by number** (the issue's
  suggestion). Wrong: revision numbers are not ordered by publish time (spec claim 12). It is pinned against by G2, G3 and R3.
- **Order by the events' instants** (`PublishedAt` / `ArchivedAt`). That would also settle R1 and R2, but the pair a republish raises
  shares one instant (`Overlay.cs:166`), so it needs a tie rule. It also makes OverlayDesigner's clock the ordering authority across
  transactions and replicas. No ADR makes that decision, and this lane does not make decisions.
- **Check in the handler, remove in the index.** Check-then-act (above).
- **Have the seed record the listing's `revisionNumber`.** It closes only the after-the-seed half of R3, adds a parse branch to the
  seeder, and changes `TrySeedOverlayReferences` and two seeder test doubles. It is not needed for the issue's defect. Smallest change
  (ADR-0036).
- **Order the two events upstream** (one queue, or one combined event). A change to ADR-0088 that would need an ADR.
- **Keep `RemoveOverlay(Guid)` and add an overload.** It leaves a revision-blind production entry point that nothing should call.

## Phase-4a colour: red (behaviour-changing)

**T001 lands the declarations first.** The signatures change, the handlers pass the values they already have, and the index **ignores**
the revision: `TryRemoveOverlay` always removes and returns `true`. T001 is behaviour-preserving, so its covering tests are the existing
system-variables suites, which must pass with only the mechanical call-site edits listed in `tasks.md` T001. The red tests then compile
against T001 and fail on assertions. A red caused by a compile error does not count.

## Tests

All new tests are unit tests over the **shipped** `InMemoryReverseIndex`, in `tests/SystemVariables.Infrastructure.Tests`. That project
references Infrastructure, and through it Application and `Shared.Contracts`, so it can drive the real handlers too. The
Application-test double (`tests/SystemVariables.Application.Tests/Fakes/InMemoryReverseIndex.cs`) is deliberately **not** given the
rule. Testing the rule there would test a copy, which is the divergence `InMemoryReverseIndexTests`' own header warns about. Names are
sentence-style (ADR-0053). Labels use the file's existing `Label(...)` helper.

### Index level: append to `tests/SystemVariables.Infrastructure.Tests/Resolution/InMemoryReverseIndexTests.cs`

Add a new section, `// ---- an archive names its revision ----`.

| ID | Test | Arrange / act | Assert (in this order) | On T001 |
|---|---|---|---|---|
| **R1** | `An_archive_of_the_superseded_revision_after_the_new_publish_leaves_the_overlay_indexed` | `Upsert(o, 2, [Label("oeeLine1")])`; `var removed = TryRemoveOverlay(o, 1)` | `LookupOverlays("oeeLine1")` is `[o]`; `LookupLabelTexts(o)` is `[Label("oeeLine1")]`; `removed` is `false` | **Red**: first assertion, `should be [o] but was []` |
| **R2** | `A_late_copy_of_an_archive_does_not_remove_the_revision_published_after_it` | `Upsert(o, 1, [Label("first")])`; `TryRemoveOverlay(o, 1)`; `Upsert(o, 2, [Label("second")])`; `TryRemoveOverlay(o, 1)` | `LookupLabelTexts(o)` is `[Label("second")]`; `LookupOverlays("second")` is `[o]` | **Red**: `should be [...] but was null` |
| **R3** | `An_archive_of_a_higher_revision_handled_after_a_lower_one_was_published_over_it_leaves_the_overlay_indexed` | `Upsert(o, 3, [Label("three")])`; `Upsert(o, 1, [Label("one")])`; `var removed = TryRemoveOverlay(o, 3)` | `LookupOverlays("one")` is `[o]`; `removed` is `false` | **Red**: `should be [o] but was []` |
| G1 | `An_archive_of_the_revision_the_index_holds_removes_the_overlay` | `Upsert(o, 2, [Label("oeeLine1")])`; `var removed = TryRemoveOverlay(o, 2)` | `removed` is `true`; `LookupOverlays("oeeLine1")` is empty; `LookupLabelTexts(o)` is null; `AllOverlays()` lacks `o` | Green |
| G2 | `An_archive_of_a_lower_revision_published_after_a_higher_one_removes_it` | `Upsert(o, 3, [Label("three")])`; `Upsert(o, 1, [Label("one")])`; `TryRemoveOverlay(o, 1)` | `LookupLabelTexts(o)` is null; `LookupOverlays("one")` and `LookupOverlays("three")` are empty | Green |
| G3 | `A_lower_numbered_publish_after_the_archive_of_a_higher_one_is_indexed` | `Upsert(o, 3, [Label("three")])`; `TryRemoveOverlay(o, 3)`; `Upsert(o, 1, [Label("one")])` | `LookupOverlays("one")` is `[o]`; `LookupLabelTexts(o)` is `[Label("one")]` | Green |
| G4 | `An_archive_of_an_overlay_the_index_does_not_hold_is_applied` | `Upsert(present, 1, [Label("oeeLine1")])`; `var removed = TryRemoveOverlay(absent, 1)` | `removed` is `true`; `LookupOverlays("oeeLine1")` is `[present]` | Green |

### Handler level, two real handlers over one shipped index: new `tests/SystemVariables.Infrastructure.Tests/Resolution/OverlayRevisionEventOrderTests.cs`

The tests construct `OverlayRevisionPublishedV3Handler` and `OverlayRevisionArchivedV1Handler` with `NullLogger<T>.Instance` and one
`InMemoryReverseIndex`. Message construction mirrors `OverlayRevisionPublishedV3HandlerTests`: one `"Text"` element whose `Text` is the
label, and an `EventMetadata` like that file's `TestMetadata`.

| ID | Test | Handled in order | Assert | On T001 |
|---|---|---|---|---|
| **H1** | `A_republish_whose_archive_is_handled_after_its_publish_keeps_the_overlay_indexed` | `Published(o, 1, "OEE {{oee}}")`, `Published(o, 2, "OEE now {{oee}}")`, `Archived(o, 1)` | `LookupOverlays("oee")` is `[o]`; `LookupLabelTexts(o)` is `["OEE now {{oee}}"]` | **Red**: `should be [o] but was []` |
| H2 | `An_archive_of_the_published_revision_removes_the_overlay` | `Published(o, 2, "OEE {{oee}}")`, `Archived(o, 2)` | `LookupOverlays("oee")` is empty; `LookupLabelTexts(o)` is null | Green |
| H3 | `A_republish_handled_in_domain_order_ends_on_the_new_revision` | `Published(o, 1, "OEE {{oee}}")`, `Archived(o, 1)`, `Published(o, 2, "OEE now {{oee}}")` | `LookupOverlays("oee")` is `[o]`; `LookupLabelTexts(o)` is `["OEE now {{oee}}"]` | Green |

### Existing guards (must pass, edited only mechanically by T001)

- `An_archive_event_after_the_seed_removes_the_seeded_overlay`: a seeded entry has no revision, so any archive removes it (FR-003, A2).
- `Seeding_an_overlay_an_event_removed_is_refused_and_it_stays_absent`: an archive of an absent overlay still marks it touched.
- `ReverseIndexSeederHostedServiceTests.An_overlay_archived_while_the_listing_was_in_flight_stays_gone` and
  `…_republished_while_the_listing_was_in_flight_keeps_its_newer_text`: the seed still yields to events.
- `OverlayRevisionArchivedV1HandlerTests.Removes_the_overlay_from_the_reverse_index` and both `OverlayRevisionPublishedV3HandlerTests`.
- Every other test in `SystemVariables.Application.Tests`, `SystemVariables.Infrastructure.Tests` and `Architecture.Tests`, including
  `HandlerDeconstructionTests` and `SystemVariablesRegistrationCharacterisationTests`.

### Counterfactuals: each applied to the fixed code, run, recorded in the PR, reverted

| # | Mutation | Must go red |
|---|---|---|
| C1 | `TryRemoveOverlay` ignores the held revision (back to today) | R1, R2, R3, H1 |
| C2 | "Max" rule: hold the highest revision seen, and ignore an archive below it | R3, G2 |
| C3 | Ignore every archive once any revision is held | G1, G2, H2 |
| C4 | `OverlayRevisionArchivedV1Handler` passes `0` instead of `revisionNumber` | H2 |
| C5 | `OverlayRevisionPublishedV3Handler` passes `0` instead of `revisionNumber` | H2 |
| C6 | `UpsertOverlayReferences` ignores a publish lower than the held revision | R3, G2 |
| C7 | A seeded entry (no revision) refuses every archive | `An_archive_event_after_the_seed_removes_the_seeded_overlay` |

The atomicity in FR-004 is not tested. A concurrency test would be red only on a lucky interleaving, and a probabilistic red is no
evidence. It is a phase-6 review item: the comparison and the removal sit inside one `lock (gate)`.

### No integration test

The rule is pure in-memory logic, fully exercised above through the real index and the real handlers. The seed and the touched mark are
unchanged, and their existing unit tests pin them. So no `tests/Integration.Tests` class is added and **no `ci-shards/shard-N.filter`
changes**. Phase 5 observes the behaviour on the real stack once.

## Latency (§IV)

**Leg: Event → overlay state (≤ 200 ms).**

- *Hot path* (a variable change fanning out): `LookupOverlays` and `LookupLabelTexts` are **unchanged**. They take no new lock and do no
  new work, so the leg's per-event cost does not move.
- *Lifecycle path* (operator publish and archive, not per event): `UpsertOverlayReferences` adds one dictionary write. `TryRemoveOverlay`
  adds one dictionary read, plus one remove on the apply path, all O(1) inside the existing `gate`. On the ignored path it skips today's
  O(names) walk.
- *Correctness*: on the failing interleaving the leg today never completes for the affected overlay. After the fix it does.
- *Evidence*: phase 5 runs `NFR_VariableResolutionLatencyTests` (shard 2), which measures this context's part of the leg (value change →
  snapshot carrying it), and quotes its figure (SC-004).

## Verification (phase 5) on the Aspire stack

The aim is to force `Archived(O, 1)` to be handled after `Published(O, 2)`, deterministically, using a real Wolverine envelope. The
procedure delivers a **late copy**, which is the path ADR-0185 describes.

1. Boot the stack on the branch head, through `/verify`. From the dashboard, take the `rabbitmq` resource's `management` endpoint and the
   credentials in its connection string (`AuditQueueProbe.cs:44-53` shows how the tests do the same).
2. Define a variable `v520` and publish overlay O, revision 1, with a text element `A {{v520}}`. Follow the HTTP calls in
   `VariableRequests` and `OverlayRequests.PublishWithLabelAsync` (as used in `TwoPlaceholdersInOneLabelTests.cs:64-75`). Set a value.
3. Read the bindings of `system-variables.SmartSentinelEye.Shared.Contracts.OverlayDesigner.OverlayRevisionArchivedV1`
   (`GET /api/queues/%2F/<queue>/bindings`). Declare a capture queue `verify-520-capture` and bind it the same way to the same exchange.
4. Branch revision 2, replace its text with `B {{v520}}`, and publish it. Both events are handled in whatever order they arrive.
   `verify-520-capture` now holds a copy of `Archived(O, 1)`.
5. Wait until both system-variables queues are empty. Then `GET /system-variables/-/snapshot?overlayIdentifier=O` should answer **200**
   with `B <value>`.
6. Take the captured message (`POST /api/queues/%2F/verify-520-capture/get`, `ackmode: ack_requeue_false`, `encoding: base64`), and
   publish its payload with its **properties and headers unchanged** to the default exchange, routing key = the system-variables
   archived queue (`POST /api/exchanges/%2F/amq.default/publish`, the call `DeadLetterDepthReadinessTests.cs:29-39` makes). Wait until
   that queue is empty.
7. **Observe on the branch.**
   - The snapshot still answers **200** with `B <value>`.
   - system-variables' structured logs carry the new `Information` line for O, revision 1.
   - Set `v520` again. The log `Pushed ResolvedOverlayTextChanged to 1 overlays after 'v520' changed.` appears, and the snapshot carries
     the new value.
8. **Counterfactual.** Repeat steps 2-7 with system-variables built from `develop` (or from the T001 commit). Step 7 answers **404**
   `OVERLAY_NOT_IN_REVERSE_INDEX`, and the value change logs no push. The no-push line is at `Debug` and is invisible at the default
   `Information` level, so the **absence** of the push line is what is observed.
9. **Genuine archive (SC-003).** On the branch, archive O's revision 2 through the API. The snapshot answers **404**.
10. Run `dotnet test tests/Integration.Tests --filter "FullyQualifiedName~NFR_VariableResolutionLatencyTests"` and quote the recorded
    figure (SC-004).
11. Delete `verify-520-capture`. Stop only the processes this run started.

If step 4's own two deliveries happen to arrive reordered, step 5 already exercises the fix on the branch (on `develop` it would answer
404). Record which happened; step 6 makes the outcome independent of it.

## Risks

- **R1-R3** (spec, *Edge cases*): accepted, recorded, not covered. R1 is the one place the fix changes an outcome for the worse: a late
  older publish followed by a genuine archive now leaves the overlay indexed instead of removed. That fails open and needs two rare
  events. Same disposition as spec 498's review item (e).
- **A1**: if system-variables ever opts into parallel listeners, publish-to-publish order is lost and R1 widens. ADR-0124 already
  requires an opt-in to argue order-independence.
- **Mechanical edit volume in T001**: about fifty test call sites gain a revision argument. It is reviewable because the rule is
  uniform: revision `1` everywhere, and no assertion, expected value or test name changes.
