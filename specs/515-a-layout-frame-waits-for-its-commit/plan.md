# Implementation Plan: A layout frame waits for its commit

**Spec**: [spec.md](./spec.md) | **Tasks**: [tasks.md](./tasks.md) | **Issue**: #3307 | **Lane**: autonomous (ADR-0144)

## Summary

The two layout domain-event handlers do two things: they capture an integration event into the outbox, and they push a SignalR frame
straight through the singleton broadcaster. `LayoutRepository.SaveAsync` dispatches them before it commits, so the frame leaves before
the write is durable, and it still leaves when the commit then fails. The fix moves the push into two Wolverine subscribers in
LayoutComposition, on `LayoutRevisionPublishedV2` and `LayoutRevisionArchivedV1`. Wolverine invokes a subscriber only after the
outbox releases the message, and the outbox releases it only after the commit. This is the relay `WallSceneChangedV1Handler` already
uses for walls (spec 258's phase-6 remediation, which found and fixed this same defect there). The domain-event handlers keep their
publish and lose their broadcast.

## Constitution and ADR check

| Rule | Status |
|---|---|
| §III bounded contexts | One context. LayoutComposition subscribes to its own `Shared.Contracts` events, as it already does for `WallSceneChangedV1`. No cross-context reference, no contract change. |
| §IV latency budget | **N/A**: an operator-action frame, not on the event-to-overlay path (spec, header). Its own SLO is costed under *Latency* below. |
| ADR-0088 + spec 021 amendment | **Restored, not changed.** A domain-event handler on the pre-commit path must "publish and do nothing else" (`0088-wolverine-defaults.md:98`). These two did more. Spec 021's survey (`research.md` R2) counted them among the eleven that only publish. |
| ADR-0185 durability | Unchanged list. Both types stay declared durable. The broker copy is written to the outbox inside the transaction; the new local copy is `BufferedInMemory` (`DurableOutboxRoutingTests.cs:137-160`). `:300` becomes stale; see the follow-ups. |
| ADR-0040 / ADR-0073 | Domain events stay in-process. The frame is built from the versioned contract, which already carries every field. |
| ADR-0113 concurrency | Unchanged. A lost Layer-2 race is still a 409 and is not retried; only its side effect disappears. |
| ADR-0152 / ADR-0112 §3 | Same seam (`ILayoutLifecycleBroadcaster`), the same lean frame, the same fab-group send. |
| ADR-0153 one instance | The subscriber runs in the one `layout-composition` process that owns the hub, like the wall relay. |
| ADR-0050 logging | Four `[LoggerMessage]` entries in `Application/Log.cs`, mirroring the wall relay's two. |
| ADR-0105 guards | `Ensure.That(message).IsNotNull()` first in each `Handle`. |
| House rule: destructure | Each subscriber reads ≥ 2 fields, so it deconstructs first, with locals named after the fields (`HandlerDeconstructionTests`). |
| ADR-0139 / §Testing | Behaviour-changing: **red**. |
| ADR-0141 `Option<T>` | No new Domain/Application signature takes a nullable. |
| New ADR needed? | **No.** |

## Design

**Chosen: Wolverine subscribers on the integration events (the issue's suggestion, verified).**

- *It ties the frame to the transaction by construction.* The local envelope is held by the same `IDbContextOutbox` as the row. It is
  released by `SaveChangesAndFlushMessagesAsync` after `SaveChanges` succeeds, and it is never released when `SaveChanges` throws (A1,
  proven by I2/I3). The broker copy is durable and written in the same transaction.
- *It adds no mechanism.* `ConventionalLocalRoutingIsAdditive`, the Application-assembly discovery and the `AddScoped` registration
  convention are already in place for `WallSceneChangedV1Handler`.
- *It is the smallest diff that removes the cause.* Two new handlers of about 25 lines, two deleted calls, four log lines and two
  registrations.

**Rejected alternatives**

- *Broadcast from the command handlers after `SaveAsync` returns.* Three handlers (publish, archive, revert) would have to re-derive
  which frames `Layout` raised. `Publish` raises `Archived(prior)` only when a prior revision exists, and `ArchiveRevision` raises
  nothing on a Draft or an already-Archived revision. That duplicates the aggregate's rules and scatters them.
- *A post-commit dispatch phase in `LayoutRepository`* (dispatch "notifications" after `CommitAsync`). That is a second dispatch
  mechanism beside spec 021's, and it would change ADR-0088's statement of how domain events are dispatched. That needs an ADR, and
  the lane may not write one.
- *Keep the pre-commit push and add compensation* (send a "never mind" frame on failure). A kiosk has already navigated away by then.

## Where the change lives

**New: `src/LayoutComposition/Application/EventHandlers/LayoutRevisionPublishedV2Handler.cs`.** The shape is
`WallSceneChangedV1Handler.cs`'s, constructor `(ILayoutLifecycleBroadcaster broadcaster, ILogger<LayoutRevisionPublishedV2Handler> logger)`:

```csharp
Ensure.That(message).IsNotNull();

var (layout, revisionNumber, name, _, _, _, publishedAt, _, metadata) = message;

if (string.IsNullOrWhiteSpace(metadata.Fab))
{
    logger.LayoutRevisionPublishedWithoutFab(layout, revisionNumber);
    return;
}

await broadcaster.PublishedAsync(
    new LayoutRevisionPublishedNotification(
        FabIdentifier.From(metadata.Fab),
        LayoutIdentifier.From(layout),
        LayoutRevisionNumber.From(revisionNumber),
        LayoutName.From(name),
        publishedAt),
    cancellationToken);

logger.BroadcastLayoutRevisionPublished(layout, revisionNumber);
```

**New: `.../LayoutRevisionArchivedV1Handler.cs`**: the same, with `var (layout, revisionNumber, archivedAt, _, metadata) = message;`
and `broadcaster.ArchivedAsync(new LayoutRevisionArchivedNotification(...))`. Each file gets a doc comment of one or two lines of why
(it runs only after the outbox releases the message, so a frame never announces an uncommitted write), and nothing more: no spec or
issue numbers (CLAUDE.md, comments rule).

**Edited: `LayoutRevisionPublishedDomainEventHandler.cs` and `LayoutRevisionArchivedDomainEventHandler.cs`.** Drop the
`ILayoutLifecycleBroadcaster` parameter, the `broadcaster.*Async` call, and the now-unused usings. Replace the `<summary>` with one
line: it translates the domain event into the integration event, and the hub frame is sent by the V2/V1 subscriber. Remove the
spec-retelling text. `ToContractTiles` stays.

**Edited: `src/LayoutComposition/Application/Log.cs`.** Add four entries beside the wall relay's:
`BroadcastLayoutRevisionPublished(Guid layout, int revision)` and `BroadcastLayoutRevisionArchived(...)` at Debug, and
`LayoutRevisionPublishedWithoutFab(...)` and `LayoutRevisionArchivedWithoutFab(...)` at Warning. The Warning text names the layout and
the revision and ends "; not broadcast."

**Edited: `src/LayoutComposition/Infrastructure/LayoutCompositionInfrastructureModule.cs`.** Append
`.AddScoped<LayoutRevisionPublishedV2Handler>().AddScoped<LayoutRevisionArchivedV1Handler>()` to `AddIntegrationEventHandlers`, after
`WallSceneChangedV1Handler`, because the registration characterisation pins the order. Widen the comment above it from "the
same-context relay" to the three same-context relays, keeping one line of why. `durableOutboxMessageTypes` is **not** touched.

**Edited (comments only)**: `src/LayoutComposition/Domain/Layout/Events/LayoutRevisionPublishedDomainEvent.cs` (its summary says the
domain event is translated "to a SignalR broadcast"; it no longer is). `LayoutRepository.cs:66-74` already states the rule correctly
and becomes true again, so it is left as it is.

**Edited (docs)**: `docs/domain/layout-composition.md`. Add the two subscribers to *Consumed* (`LayoutRevisionPublishedV2` and
`LayoutRevisionArchivedV1`, "published by this context too"), and make the sentence under the table count the relays correctly.

**Not touched**: `Shared.Contracts`, `ServiceDefaults` (including `WolverineDefaults.cs` and its comment, which names the wall relay
as its example), `SignalRLayoutLifecycleBroadcaster`, the hub, `Layout`, the command handlers, the endpoints, the AppHost, every
frontend, and `docs/adr/*`.

## Messaging and routing — what phase 4 must check, not assume

The flow after the change, for `POST .../publish` on the one `layout-composition` instance:

```
HTTP → PublishRevisionCommandHandler → Layout.Publish → LayoutRepository.SaveAsync
  ├─ dispatch (pre-commit): LayoutRevision{Archived,Published}DomainEventHandler
  │     → IEventBus (OutboxEventBus) → IDbContextOutbox.PublishAsync
  │         ├─ rabbitmq route (durable): envelope row INSERTed in the request's transaction
  │         └─ local route (BufferedInMemory): held in the outbox's outstanding list
  └─ CommitAsync = SaveChangesAndFlushMessagesAsync
        ├─ SaveChanges throws (409) → transaction rolled back → nothing released → no frame
        └─ commit → flush → local queue → LayoutRevision{Published V2,Archived V1}Handler → broadcaster → hub group
                         → broker → AuditObservability (unchanged) [+ possibly layout-composition's own queue, A2]
```

Phase 4 records two observations in the PR. Neither gates the merge:

1. **The routes.** The same-context facts in `DurableOutboxRoutingTests` already say there is one durable broker route and one
   in-memory local route. Nothing more needs to be shown.
2. **The frame count per committed publish**, from I1's output (FR-007). If it is 2 per type, the broker copy is reaching the context's
   own listener too. File the follow-up; it applies to walls as well.

## Tests

The suffix after each test name is its colour on unfixed `develop`. "Red" means it fails **on an assertion**: a compile error or an
exception from host start-up is not the red (spec 509's rule).

### Unit, application layer (`tests/LayoutComposition.Application.Tests`, no Docker)

The three existing domain-handler test files construct the handlers with `new X(bus, broadcaster)`. The fix removes that constructor
parameter. For the fix commit to touch no test file (FR-008), the red commit **first** switches those constructions to a
signature-agnostic factory. The factory is one new file, `Fakes/DomainEventHandlerFactory.cs`: `Create<T>(FakeEventBus,
FakeLayoutLifecycleBroadcaster)` returns `ActivatorUtilities.CreateInstance<T>(provider)` over a provider holding both fakes.
`ActivatorUtilities` comes with `Logging.Abstractions`. If `ServiceCollection` is not reachable transitively, use a five-line
dictionary-backed `IServiceProvider` instead. That switch is a behaviour-preserving edit of the tests: run the project green before
and after it, unmodified otherwise.

- **R1 (red)**: `LayoutRevisionPublishedDomainEventHandlerTests.Handle_publishes_V2_with_the_tile_set_and_sends_no_frame`. This is
  the existing `..._and_broadcasts_a_lean_notification`, renamed. Its two broadcaster lines become
  `broadcaster.Published.ShouldBeEmpty("the domain-event handler runs before the commit; the frame belongs to the V2 subscriber")`.
  Fails today: one notification.
- **R2 (red)**: `LayoutRevisionArchivedDomainEventHandlerTests.Handle_publishes_the_integration_event_and_sends_no_frame`, the same
  change to `Handle_publishes_integration_event_and_broadcasts_notification`.
- **Deleted, each superseded** (recorded in the PR so that nobody reads it as a weakened gate):
  - `LayoutRevisionPublishedTileMappingCharacterisationTests.The_lean_notification_names_the_fab_layout_revision_name_and_timestamp`
    is superseded by **R4**, which asserts the same five fields on the frame the subscriber now builds.
  - `...The_integration_event_is_published_before_the_broadcast`: its premise, a broadcast from the domain handler, is the defect.
    It is superseded by **R1** (no broadcast there) and **G1** (the publish still precedes the commit).
  - The `BroadcastCountingBus` nested class those tests used goes with them.

### Unit, infrastructure layer (`tests/LayoutComposition.Infrastructure.Tests`, no Docker)

**`LayoutRepositoryFrameTests.cs` (new).** Composition: `LayoutRepository` over a `LayoutCompositionDbContext` on an unconnected
Npgsql string, following the `EventRepositoryOutboxTests` precedent. Add a real `DomainEventDispatcher` over a `ServiceCollection`
that registers the two **real** domain-event handlers by type, as `AddDomainEventHandlers` does, so DI builds them whatever their
constructor. Add private nested fakes: a recording `IEventBus`, a recording `ILayoutLifecycleBroadcaster`, and an `ITransactionalCommit`
that is either scripted to throw or snapshots the other two when called. The aggregate: `Layout.CreateDraft`, then `Publish(1)`,
`BranchDraft`, `ClearPendingEvents`, `Publish(2)`. It is then `Add`ed, and the pending events are `Archived(1)` and `Published(2)`.

- **R3 (red)**: `A_save_whose_commit_fails_sends_no_frame`. The commit throws `DbUpdateConcurrencyException`. `SaveAsync` rethrows
  it, and the broadcaster recorded no layout frame. Fails today with two.
- **G1 (guard, green before and after)**: `Both_announcements_are_captured_before_the_commit`. The commit's snapshot of the bus is
  `[LayoutRevisionArchivedV1, LayoutRevisionPublishedV2]`. This pins spec 021 FR-001 against a "fix" that publishes after the commit.

**`LayoutLifecycleRelayTests.cs` (new).** Boot Wolverine as `WallSceneSwitchFailurePolicyTests` does:
`Host.CreateApplicationBuilder()`, `IncludeAssembly(typeof(Application.Queries.GetWallQuery).Assembly)`,
`StubAllExternalTransports()`, and production's `ServiceLocationPolicy.AllowedButWarn`. Register a recording
`ILayoutLifecycleBroadcaster` singleton and a capturing `ILoggerProvider`. Invoke through a scoped `IMessageBus.InvokeAsync`. Each
test first asserts `graph.ChainFor<T>().ShouldNotBeNull(...)`, so that today's missing handler fails on an assertion rather than
throwing from `InvokeAsync`. Driving the subscribers through Wolverine also proves they are *discovered*, which a direct `new` would
not, and the red commit needs no seam class.

- **R4 (red)**: `A_LayoutRevisionPublishedV2_is_relayed_as_a_lean_published_frame_to_its_fab`. One `Published` notification carrying
  `FabIdentifier.From("munich")`, the layout, the revision, the name and `PublishedAt`, taken from the event's fields.
- **R5 (red)**: `A_LayoutRevisionArchivedV1_is_relayed_as_an_archived_frame_to_its_fab`. The four fields, the same way.
- **R6 (red)**: `An_event_with_no_fab_is_not_relayed_and_says_so`, a theory over both types with `Metadata.Fab` null. No frame, and one
  Warning naming the layout.

### Architecture (`tests/Architecture.Tests`, no Docker)

- **R7 (red)**: `LayoutCompositionRegistrationCharacterisationTests.ExpectedRegistrations` gains, after `WallSceneChangedV1Handler`'s
  line, `"Scoped LayoutRevisionPublishedV2Handler -> LayoutRevisionPublishedV2Handler"` and
  `"Scoped LayoutRevisionArchivedV1Handler -> LayoutRevisionArchivedV1Handler"`. The domain-handler lines are unchanged, because
  their service and implementation types stay the same.

### Integration (`tests/Integration.Tests/LayoutComposition/LayoutFramesFollowTheCommitIntegrationTests.cs`, new; Aspire stack)

Add a clause to **`ci-shards/shard-3.filter`**. Shard 3 and shard 1 tie for fewest classes (53). Shard 3 already holds
`AggregateVersionConflictIntegrationTests`, which works on the same row and token. #3300 is editing `shard-1.filter`, so shard 3 also
avoids a rebase conflict.

**The deterministic race (A3).** Each test makes the layout with the admin client in munich: register a camera, create the layout, and
publish revision 1. I1 and I2 also branch revision 2. The test then connects the hub with the admin token and records every
`LayoutRevisionPublished` and `LayoutRevisionArchived` frame for **this** layout, with its revision. It reads version N, then opens its
own transaction on `layout-composition-db` and takes the `layouts` row:

- **I1**: `SELECT 1 FROM layouts WHERE layout_id = @id FOR UPDATE`.
- **I2, I3**: `UPDATE layouts SET version = version + 1 WHERE layout_id = @id`. This is the competing writer's committed bump, still
  uncommitted.

The test then starts the request with `If-Match: "N"` and does not await it. MVCC reads do not block, so the handler passes Layer 1,
mutates, dispatches, and blocks in `SaveChanges` on the row. The test polls until
`SELECT count(*) FROM pg_stat_activity WHERE @ownPid = ANY(pg_blocking_pids(pid))` ≥ 1, with a 30 s deadline (ADR-0150: the deadline
is a failure bound, not a wait). Only now is "no frame yet" meaningful: today's frame was sent during dispatch, before the blocking
`UPDATE` was issued. Hold for at most about 10 s in total, well under the 30 s command timeout.

- **I1 (red)**: `A_published_frame_arrives_only_after_its_commit_and_the_refetch_reads_the_new_revision`. While the request is
  blocked, a 2 s settle shows no frame for the layout. Today it fails here. Then roll back, which releases the lock. The response is
  200, and both `Archived(1)` and `Published(2)` arrive (condition wait, 10 s). A `GET` issued from the `Published` handler shows
  revision 2 Published and revision 1 Archived. Write the frame count per type to the test output (FR-007).
- **I2 (red)**: `A_publish_that_loses_the_version_race_sends_no_frame`. There is no frame while the request is blocked (today it
  fails here). Then commit the bump. The response is 409 with title `AGGREGATE_VERSION_STALE`. After a 6 s silence window
  (`OverlayFrameFabScopingIntegrationTests`' precedent for a negative), there is still no frame for the layout.
- **I3 (red)**: `An_archive_that_loses_the_version_race_sends_no_frame_and_the_layout_stays_live`. The same as I2, archiving
  revision 1. In addition, a final `GET` shows revision 1 still Published.

The negative windows are bounded waits, not counts. They follow a positive condition (the backend is observed blocked), which is what
makes the silence evidence.

### Must pass unmodified (guards)

Everything in `tests/LayoutComposition.Application.Tests` except the three files above and the new factory. Also
`tests/LayoutComposition.Infrastructure.Tests/WallSceneSwitchFailurePolicyTests.cs`: its "no other chain gained a failure rule" now
also covers the two new chains, which gain none. Also `tests/ServiceDefaults.Tests/DurableOutboxRoutingTests.cs`,
`tests/Architecture.Tests/Messaging/DurableOutboxListTests.cs` and `HandlerDeconstructionTests`, and in `Integration.Tests`:
`SignalRRevocationIntegrationTests`, `LayoutLifecycleIntegrationTests`, `AggregateVersionConflictIntegrationTests` and
`OverlayFrameFabScopingIntegrationTests`.

## Latency

**§IV: N/A** (spec, header). The local SLO is spec 003 FR-011: archive → frame ≤ 1 s at p95, measured from the command's completion.
Last observed at 95-283 ms (`SignalRRevocationIntegrationTests.cs:19-24`).

**What the change adds to that path**: the frame used to leave *before* the commit. Now it leaves after (a) the commit and (b) one
in-process local-queue handoff.

- (a) is one batched `UPDATE` plus `COMMIT` on a request that already did them. The whole create-plus-publish round trip, commit
  included, is held under 500 ms by `LayoutLifecycleIntegrationTests`.
- (b) is an in-memory channel write and a worker pickup, with no broker and no I/O. It is **estimated** at low single-digit
  milliseconds, not measured.

The HTTP response gets marginally faster, because the SignalR send no longer runs inline. **Guard**: `SignalRRevocationIntegrationTests`
measures archive→push through exactly the new path, unmodified, against its 1000 ms threshold. The PR quotes the figure it prints
(SC-002).

## Verification (phase 5)

1. Run the unit suites and the integration class on the stack, then quote R1-R7 and I1-I3 green, G1 green, and the guards green and
   unmodified.
2. Quote `SignalRRevocationIntegrationTests`' printed archive→push figure.
3. Quote I1's frame counts (FR-007).
4. Optional, if /verify takes it: on a running stack, open the kiosk picker, publish a revision from the console, and watch the
   picker refresh. In the trace, the `LayoutRevisionPublishedV2Handler` consumer span should start after the request's
   `UPDATE layouts` span ends. Spec 296's trace reading (`verification.md` §6, `:212-276`) shows how.

## Risks

- **A1 wrong for the pinned Wolverine** (the local envelope is released before the commit). Then I2/I3 stay red after the fix. That
  would also mean the wall relay is broken. Stop and report; do not work around it in this spec.
- **The Wolverine-hosted unit tests (R4-R6) cannot build the chain** (codegen drops a handler silently, `WolverineDefaults.cs:78-91`).
  Mitigated by registering the broadcaster and logging, and by `AllowedButWarn`. If the chain still cannot be built, the test-writer
  reports it rather than switching to direct construction.
- **The lock-hold integration pattern is new to this repository.** It is kept to one class, documented in its own summary, and uses
  only `pg_blocking_pids`, available since Postgres 9.6.
