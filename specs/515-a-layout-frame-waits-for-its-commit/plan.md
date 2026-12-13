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

**Revision 1 (2026-12-13).** The fix made the first relayed frame in a fresh process wait 1.1-5.2 s on Wolverine building the
relay's handler chain, and that breaks spec 003 FR-011's 1 s guard. LayoutComposition now builds the two relay chains while it
starts. See *Revision 1* at the end of this file.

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
| Revision 1: start-up work | Spec 023 FR-006/FR-007 set the rule for work moved into start-up: a service must not serve before that work is done, and the added time is stated. The build runs in `StartAsync`, before the server starts, and logs its duration. ADR-0154: no health check is added. `TypeLoadMode` and `WolverineDefaults` are unchanged. |
| New ADR needed? | **No.** Re-checked for Revision 1; see its *Escalation check*. |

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
  milliseconds, not measured. **Revision 1 corrects this.** Warm, the whole archive→frame took 12 ms. The first relayed message in
  a process, however, also waits for its handler chain to be built: 1.1-5.2 s. The estimate missed that cost.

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

## Revision 1 (2026-12-13): the first frame after a restart waits on code generation

### The failure

`SignalRRevocationIntegrationTests` fails its 1000 ms guard when it runs alone on a freshly started stack. On ce1b4f6e it measured
1117, 1224, 1617 and 5160 ms (T025), against 97 ms on unfixed code. A second archive on the same stack took 23 ms.

### Cause, with evidence

Wolverine 6.60.0 runs on `TypeLoadMode.Dynamic` (`Directory.Packages.props:67-72`), so it builds a handler chain the first time a
message of that type is handled. The build happens in `HandlerGraph.resolveHandlerFromChain`, under **one process-wide lock**
(`_compilingLock`). It logs `Starting to compile chain {MessageType}` and `Finished building the chain {MessageType}` at Debug. The
source is the package's own commit, 3542c6aa: `src/Wolverine/Runtime/Handlers/HandlerGraph.cs:34` and `:326-368`. The first build
in a process includes the C# compiler's cold start. Later builds reuse the loaded compiler and JasperFx's static metadata-reference
cache (`JasperFx.RuntimeCompiler/AssemblyGenerator.cs:39`), so they are cheap.

Unfixed code built nothing in layout-composition during the guard: neither type had a local handler. After the fix, the guard's own
setup publish starts the process's first build. The archive's relay then waits on the lock behind that build, and afterwards builds
its own chain.

**Run 1** used a fresh stack, with `Wolverine.Runtime.Handlers.HandlerGraph` logging at Debug. A scratch probe repeated the guard's
sequence. The verbatim output is in the lane's `diag_3307.txt`, for the PR.

| UTC (20:47:…) | Observed |
|---|---|
| 13.074 | `Starting to compile chain LayoutRevisionPublishedV2`. This is the setup publish's post-commit flush. |
| 13.117 | The publish answered (client side). |
| 13.158 / 13.204 | The archive was sent, and answered in 47 ms. |
| 14.490 | `Finished building the chain LayoutRevisionPublishedV2`: **1416 ms**, the first build in the process. |
| 14.496 | `Starting to compile chain LayoutRevisionArchivedV1`. The archive's flush had been waiting on the lock for **1.29 s**. |
| 14.760 | `Finished building the chain LayoutRevisionArchivedV1`: **264 ms**. |
| 14.764 / 14.765 | `Broadcast LayoutRevisionArchived` twice: the local copy and the broker copy, released by the same build. |
| | archive→frame: **1607 ms**. |

Later in the same process, the first `WallSceneChangedV1` build took **17 ms**, and switch→frame was 35 ms. Warm, archive→frame was
12 ms and switch→frame was 7 ms.

**Run 2** was an intervention on two fresh stacks. A scratch hosted service, registered after `AddLayoutCompositionInfrastructure`,
called `HandlerGraph.HandlerFor` for the relay types in `StartAsync`. The **unmodified** guard then ran alone and passed at **41 ms**
and **50 ms**. The start-up builds took:

- `LayoutRevisionPublishedV2`: 2048 and 2881 ms (the first build in the process);
- `LayoutRevisionArchivedV1`: 21 and 45 ms;
- `WallSceneChangedV1`: 26 and 25 ms.

The server's address list was empty when the warm-up began. `ApplicationStarted` fired 178 and 221 ms after it ended.

| Candidate | Verdict | Evidence |
|---|---|---|
| First-use code generation of the relay chains (the engineer's guess) | **Confirmed, and refined** | Run 1's build lines bracket the whole wait, and Run 2 removes it. The archive first waits for the *publish* relay's build, through the shared lock, and then builds its own chain. |
| The C# compiler loading on the process's first compile | **Confirmed as the dominant part** | The first build took 1416, 2048 and 2881 ms. Every later build took 17-264 ms. |
| A durable local queue, or the outbox polled by the durability agent | **Ruled out** | The publish relay's build began at 13.074, inside the publish request, which answered at 13.117. The local copy was therefore dispatched at the post-commit flush, not on a poll. The local route is `BufferedInMemory` (`DurableOutboxRoutingTests.cs:137-160`). Warm archive→frame is 12 ms. |
| The RabbitMQ listener starting lazily | **Ruled out** | `Started message listening at rabbitmq://queue/layout-composition.…LayoutRevisionArchivedV1` was logged at 08.503, 4.7 s before the archive. Both copies were broadcast within 5 ms of `Finished building the chain`, because both waited on the same build. That is the "same millisecond" the engineer observed. |
| SignalR, the broadcaster or the hub | **Ruled out** | On a cold stack, unfixed code sends through the same broadcaster and hub in 97 ms. |

### Decision: build the two relay chains at start-up

**New: `src/LayoutComposition/Infrastructure/LayoutRelayWarmUpHostedService.cs`.** A `public sealed` `IHostedService` with the
constructor `(HandlerGraph handlers, ILogger<LayoutRelayWarmUpHostedService> logger)`. `StartAsync` calls
`handlers.HandlerFor(messageType)` synchronously for `typeof(LayoutRevisionPublishedV2)` and then `typeof(LayoutRevisionArchivedV1)`.
It logs each build's duration, measured with `Stopwatch.GetTimestamp` and `Stopwatch.GetElapsedTime`, and returns
`Task.CompletedTask`. `StopAsync` returns `Task.CompletedTask`. The doc comment is one or two lines of why and names no spec or
issue.

- *The build runs in `StartAsync`, not in a `BackgroundService`.* `WebApplication` starts hosted services in registration order,
  before its server. Nothing is answered, `/health` included, until both chains are built. Spec 023 FR-006 set this rule for work
  moved into start-up.
- *No try/catch.* A chain that cannot be built now stops the host at start-up, instead of failing every frame afterwards. This is
  accepted, because the alternative today is a silent loss.
- *No null check.* A missing chain is caught by R4, R5 and R9, not at start-up. Adding the check would be drive-by validation.
- *Two types, not three.* Once the compiler is warm, `WallSceneChangedV1`'s first build measured 17-26 ms, inside spec 263's "≤ 1 s"
  without being named. This spec put only the two layout chains on FR-011's path.

**Edited: `src/LayoutComposition/Infrastructure/Log.cs`.** Add:

```csharp
[LoggerMessage(Level = LogLevel.Information, Message = "Built the {MessageType} relay handler at start-up in {ElapsedMilliseconds} ms.")]
public static partial void RelayHandlerBuiltAtStartup(this ILogger logger, string messageType, long elapsedMilliseconds);
```

**Edited: `LayoutCompositionInfrastructureModule.cs`.** Add `builder.Services.AddHostedService<LayoutRelayWarmUpHostedService>();`
directly after the `AddWolverineForContext<…>(…)` call, with one line of why: hosted services start in registration order, and the
handler graph exists only once Wolverine's runtime has started.

**Edited (docs): `docs/domain/layout-composition.md:140`.** Add one sentence: the two layout relays' chains are built at start-up,
so the first frame after a restart does not wait on code generation.

**Not touched**: everything FR-006 lists, plus `Directory.Packages.props` and Wolverine's `TypeLoadMode`. `durableOutboxMessageTypes`
is still not edited.

### Rejected alternatives

- *`TypeLoadMode.Static` with pre-generated code, or a warm-up of every chain in `WolverineDefaults`.* Either is solution-wide,
  touches `ServiceDefaults` (FR-006), and decides something for every context. It is escalated as a follow-up (spec, *Out of
  scope*), not taken here.
- *Warm any one chain, which only pays the compiler's cold start.* Run 1 shows that a second build can still take 264 ms under load,
  and the archive's chain would still be built on the request path. Naming the two chains removes both costs.
- *A post-commit mechanism with no Wolverine chain*, such as a callback on `ITransactionalCommit` or a hand-written
  `IMessageHandler` registered with `AddMessageHandler`. The callback changes `Shared.CQRS`, `ServiceDefaults` and ADR-0088's dispatch
  model, which needs an ADR. The hand-written handler introduces a pattern nothing in this repository uses, next to a conventional
  relay that works. Either would also re-open the adversary's (a)-(e).
- *Raise the guard's budget, or warm up inside the test.* Either weakens a gate. The guard is not touched.

### Escalation check

Neither condition holds:

1. There is no solution-wide code-generation change. `TypeLoadMode` stays `Dynamic`, and `WolverineDefaults` and the other contexts
   are not touched.
2. No ADR is contradicted. ADR-0088's dispatch is unchanged, ADR-0154 gains no health check, and ADR-0185's routes are unchanged. A
   start-up-once hosted service already has a precedent: `KioskPrivilegeSweepHostedService.cs:31`, listed in ADR-0153's table.

**No new ADR and no human decision are needed for this fix.** The solution-wide question it exposes is a follow-up.

### Tests (Revision 1)

Phase-4a colour: **red**. This is behaviour-changing: start-up now builds the chains, and the first frame no longer waits.

- **The guard, already observed red cold.** `SignalRRevocationIntegrationTests` is unmodified. It failed cold on ce1b4f6e at
  1117/1224/1617/5160 ms (T025), and at 1607 ms in Run 1's guard-shaped probe. Those figures are its red, so it is not run red again.
- **R8 (red)**: `LayoutCompositionRegistrationCharacterisationTests.ExpectedRegistrations` gains
  `"Singleton IHostedService -> LayoutRelayWarmUpHostedService"`, after the `ITransactionalCommit` line. This pins the registration
  and its position after Wolverine's. Like `KioskPrivilegeSweepRegistrationTests`, it is declaration only.
- **R9 (red)**: `tests/LayoutComposition.Infrastructure.Tests/LayoutRelayWarmUpTests.cs` (new). The host has the shape of
  `LayoutLifecycleRelayTests`' `Relay.StartAsync`, copied into the new file with private nested fakes:
  - `Host.CreateApplicationBuilder()`;
  - a capturing `ILoggerProvider`, with `Wolverine.Runtime.Handlers.HandlerGraph` at Debug;
  - a recording `ILayoutLifecycleBroadcaster`;
  - `UseWolverine` with the Application assembly, `AllowedButWarn` and `StubAllExternalTransports()`.

  After `UseWolverine`, the test looks the warm-up up by name:
  `typeof(LayoutCompositionInfrastructureModule).Assembly.GetType("SmartSentinelEye.LayoutComposition.Infrastructure.LayoutRelayWarmUpHostedService")`.
  It asserts `ShouldNotBeNull("nothing builds the layout relay chains at start-up")`, then registers the type with
  `AddSingleton(typeof(IHostedService), type)`. The name lookup makes today's red an assertion failure. A direct reference would be
  a compile error, which spec 509's rule does not accept as a red.
  - **R9a** `Both_layout_relay_chains_are_built_while_the_host_starts`. Once `StartAsync` has returned, and before any message is
    sent, the capture holds `Finished building the chain LayoutRevisionPublishedV2` and
    `Finished building the chain LayoutRevisionArchivedV1`.
  - **R9b** `The_first_layout_frames_after_start_build_nothing`. Note the capture's length after start. Then `InvokeAsync` one
    `LayoutRevisionPublishedV2` and one `LayoutRevisionArchivedV1` for fab munich. One frame of each is recorded, and no
    `Starting to compile chain` entry follows the noted position.

  Both are red today, at the lookup. R9a would also catch a warm-up whose `StartAsync` returns before the builds finish.

**Why no cold timing test.** The cold figure depends on the machine: 1.1-5.2 s on one box. CI's test order also decides whether the
guard runs cold at all. A timed start-up test would therefore be either flaky or vacuous. The cold figure belongs to phase 5,
measured on fresh stacks (SC-002). R8 and R9 are deterministic.

**Must still pass unmodified**: every guard in *Must pass unmodified (guards)*, R1-R7, I1-I3, G1, and the adversary's classes. The
T007 harness keeps its own warm-up, which is now redundant but harmless. Test files are not edited outside T027-T028.

### Latency (Revision 1)

- **§IV: still N/A** for these frames (spec, header).
- **FR-011's path.** Cold, without the warm-up: 1117-5160 ms. Cold, with it: 41 and 50 ms (Run 2, scratch, n=2). Warm: 12 ms.
- **Start-up** takes 2.1 s and 3.0 s longer (Run 2), almost all of it the compiler's cold start. That cost was already paid on the
  first layout write; it now moves out of a request.
- **Side effect on a §IV leg: Event → overlay state (≤ 200 ms).** This applies only to the first event after a layout-composition
  restart, and in the improving direction. The compiler's cold start (1.4-2.9 s) is paid at start-up, not by whichever §IV relay
  chain (`OverlayHighlightRequestedV1`, `ResolvedOverlayTextChangedV3`, …) happens to be built first. Their own first build remains;
  for other chains it measured 17-264 ms. Steady state is unchanged, because nothing on the per-message path changes. **This is
  inferred from Runs 1-2. It is not measured for the §IV chains.**

### Verification additions (phase 5, T030)

1. SC-002 cold: run the guard alone on at least three fresh stacks, and quote every figure.
2. SC-005: from one of those runs, quote layout-composition's two `Built the … relay handler at start-up` lines and the
   `Now listening on` line that follows them.
3. FR-007: quote I1's count, which is still 2 per type (A2).

### Risks (Revision 1)

- **Start-up is 2-3 s longer.** It may be about 5 s under contention, judging by the 5160 ms sample. Readiness is liveness
  (ADR-0154), no Kubernetes probe exists yet, and the fixture's start-up budget is 8 minutes.
- **R9 reads Wolverine's own Debug log text.** A Wolverine bump that changes the text fails R9a's positive assertion loudly; it
  cannot make the test pass silently.
- **A cold-red commit range, accepted in writing.** On ce1b4f6e, 585b6f8d, 5a4579f0, 4bd8e644 and 739777e5, the existing
  guard `SignalRRevocationIntegrationTests` fails when run cold, until 99da3768 lands the warm-up. This is **not** ADR-0087's
  red/green-pair exception: that covers a new red test and its next-commit fix. Here a production commit broke a guard that was
  already green. Folding the warm-up into the relay switch was considered and not done, because it would reorder the recorded
  red evidence for no gain. A bisect for a cold-latency regression that lands in this range should skip it.
