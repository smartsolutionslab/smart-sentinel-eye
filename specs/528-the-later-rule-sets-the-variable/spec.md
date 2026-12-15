# Feature Specification: Two rules setting one variable from one event both apply, and the later one stays

**Feature Branch**: `fix/3315-variable-request-dedup-key`

**Created**: 2026-12-14

**Status**: Ready for plan. No `[NEEDS CLARIFICATION]` markers remain. Assumptions are marked **[ASSUMPTION]**. Nothing is blocked:
the ordering question is answered by decisions already taken (*Is "last wins" guaranteed?*).

**Revision 2** (phase 6, 2026-12-14): the wording below is corrected where the review found it wrong. "Last wins" now names its
send-failure hole (R-send, review I1). The failure-policy premise no longer claims that none exists in `src` (I2). *Deploy* states that
the schema and the binary change together (CR-2, N7). SC-002 no longer uses equal `xmin` as its criterion (phase 5). The behaviour
specified is unchanged. The revision-2 work is in plan, *Revision 2*.

**Issue**: #3315. **Lane**: autonomous (ADR-0144), `agent:ready`. **Base**: `origin/develop` at `63000828` (spec 522 merged).

**Input**: "SystemVariables: two rules setting the same variable from one event — the first value wins, spec 007 FR-012 says the last"
(#3315).

**Governing decisions**:
- **Spec 007 FR-012** (`specs/007-automation/spec.md:282-288`): all matching Active rules fire in `createdAt` order, and for
  `SetVariableValue` the later-fired rule's value overwrites earlier ones. US4 (`:162-180`) expects `oeeLine1` to end at `75`.
  Spec 007 also rules out multi-action rules ("One action per rule", Out of scope), so a rule yields at most one request per event.
- **Spec 296 FR-012** (`specs/296-the-rule-that-turns-the-wall/spec.md:375-380`): the wall-switch request is applied "at most once
  per (rule, causing event)… The rule is part of the key so that two rules firing on one event both apply". This spec applies the same
  decision to variables. It invents no new key design.
- **ADR-0073**: an additive optional field with a safe default does not bump the version. Precedent: spec 403 (#3008) added
  `int? PreviousVersion = null` to `CameraAddressChangedV1`, with no `V2`.
- **ADR-0088** (eager EF transactions), **ADR-0124** (one listener per queue unless delivery order does not change outcomes),
  **ADR-0153** (one instance per service), **ADR-0185** (this type is sent Inline, not durably), **ADR-0067** (migrations),
  **ADR-0103** (integration tests on the Aspire fixture), **ADR-0139/ADR-0144** (red first), ADR-0036 (smallest change).
- **Spec 522** (merged as `63000828`) sweeps this table by `seen_at` and deletes by `ctid`. Its outer `DELETE` does not re-check the age,
  which is safe only while the table is insert-only (comment on #3315).

**New ADR needed**: **No.** The key shape is spec 296 FR-012's. The contract change is ADR-0073's additive case. The ordering rests on
ADR-0088, ADR-0124 and ADR-0153 as they stand.

**Latency budget (§IV): leg touched: Event → overlay state (≤ 200 ms).** The reservation's `INSERT` gains one UUID column, and the
primary key widens by 16 bytes. The second rule's write now happens, as spec 007 always intended. Each write costs what it cost before.
Phase 5 measured a sub-path, not the leg, and no leg figure is claimed (plan, *§IV*).

## The issue's claims, checked (`develop` at `63000828`, by reading)

| # | Claim in #3315 | Verdict | Evidence |
|---|---|---|---|
| 1 | Duplicate requests are detected on `(fab, variable_name, causing_event_identifier)` | **True** | `VariableValueRequestDedupStore.cs:26-28`, primary key from `20260810050706_FabScopeVariableValueRequestDedup.cs:80-81`. |
| 2 | Two rules firing on one event for one variable share all three | **True** | One event's effects all get the same `fab` and `eventIdentifier` (`FabEventIngestedV1Handler.cs:62-72`, the `metadata` and `causation` built per effect from the same two values). Both requests name the same variable. |
| 3 | "(or two actions)" | **False today** | A rule has exactly one action (`Rule.cs:42`; spec 007 Out of scope: "Multi-action rules. One action per rule"). `RuleEvaluator.AddEffect` adds at most one effect per rule (`RuleEvaluator.cs:41-48`, `:52-80`). **No action ordinal is needed**: `(rule, causing event)` names one request. |
| 4 | The second is dropped as a dedup hit; the stored value ends as 50 | **True** | `SystemVariableValueRequestedV1Handler.cs:56-61` returns after `DedupHit`. Rule-a's request is emitted first (`InMemoryRuleCache.cs:68` sorts by `CreatedAt`) and is handled first (*Is "last wins" guaranteed?*), so the **first** value wins. |
| 5 | `RuleEvaluatorTests.cs:210-214` "asserts the opposite outcome" | **False** | The test (`:191-215`) asserts only that the **producer** emits both effects in `createdAt` order (`50`, then `75`). That is correct under FR-012 and stays green, unmodified. Its comment (`:210-212`) claims the consumer then applies both so `75` survives. That claim is what was false, and this fix makes it true. No edit. |
| 6 | Do not key on `Metadata.EventIdentifier`: it is minted per handler attempt | **True** | `FabEventIngestedV1Handler.cs:70` mints `Guid.CreateVersion7()` inside the effect loop, so a re-run of the producer (a redelivered `FabEventIngestedV1`) publishes the same decision under new identifiers. The same file's header (`:29-39`) claims the opposite, that `Metadata.EventIdentifier` is "the correct dedupe key". This spec corrects that comment. |
| 7 | Same bug class as #2214 | **True** | Spec 296 FR-012 applied the #2214 lesson to walls (`IWallSwitchRequestDedupStore.cs:6-14`). Variables never got it. |

**Why nothing caught it**: spec 007's US4 independent test ("`oeeLine1` ends at `75`") was only ever run at the evaluator, and the
evaluator is right. No test drove two rules through the consumer.

## Is "last wins" guaranteed after the fix?

**Yes, absent a transient send failure, and without a sequence number.** The fix makes both requests apply. They are then applied in
arrival order. Arrival order equals `createdAt` order because of decisions and defaults that already hold, as long as every send
succeeds the first time (*R-send*):

1. **Emission order.** The cache sorts each bucket by `CreatedAt` (`InMemoryRuleCache.cs:68`). The producer publishes effects
   sequentially in that order (`FabEventIngestedV1Handler.cs:55-65`). Wolverine flushes a handler's outgoing envelopes in insertion
   order, one awaited send at a time (`MessageContext.flushOutgoingMessagesAsync`, decompiled from WolverineFx 6.60.0). That holds
   while each send succeeds. A send that fails is retried in the background (*R-send*).
2. **One queue.** Both requests go to the one `system-variables.…SystemVariableValueRequestedV1` queue (ADR-0088 queue isolation).
3. **One consumer, one at a time.** SystemVariables passes no `listenerCount` (`SystemVariablesInfrastructureModule.cs:62-73`), so one
   listener (ADR-0124: a context whose outcome depends on order keeps one listener). No code sets `ConsumerDispatchConcurrency`, and
   WolverineFx.RabbitMQ 6.60.0 documents that at the default of 1 "an Inline listener runs strictly one message at a time". One instance
   (ADR-0153).
4. **No requeue.** None is registered for SystemVariables. Three failure policies exist in `src`, and each is scoped to another
   context's chain: `RetireStreamFailurePolicy` (StreamDistribution), `WebhookIntegrationRevokedFailurePolicy` (Identity) and
   `WallSceneSwitchFailurePolicy` (LayoutComposition). This chain therefore inherits Wolverine's default, which moves a message to the
   error queue on the first failure (`FailureRuleCollection.DetermineExecutionContinuation`, decompiled). A failed request is then never
   put back behind a later one. The default is inherited, not pinned: **#3438** pins `MoveToErrorQueue` on this chain, mirroring
   `WallSceneSwitchFailurePolicy`.

**Residuals** (stated, not fixed; none needs a decision in this issue):
- **R-send**: Automation sends Inline (ADR-0185), and a send that fails transiently is retried in the background. WolverineFx's
  `UseSyncRetryBlock` defaults to `false` (backend review I1, by reading). A channel blip on rule-a's send can let rule-b's send
  overtake it. Rule-a's older value then lands last. No test exercises it: R2 and M6 observe the success path only. **#3439**
  tracks it. It is a cross-context decision, not `agent:ready`.
- **R-tie**: two rules with an identical `CreatedAt` sort in an unstable order (`List.Sort`). FR-012 does not define a tie. **#3440**
  tracks a tie-break on the rule identifier.
- **R-replay**: an operator replays a dead-lettered request after a later one was applied. The older value then overwrites the newer.
  That is an operator action within ADR-0189's 14 days.
- **R-scale**: a second listener, a second replica or a raised dispatch concurrency breaks (3). ADR-0124 and ADR-0153 already forbid
  each of these for a context whose outcome depends on order, and SystemVariables is such a context.
- **R-deploy**: requests without a rule (published before this change) keep today's key, so for them the first value still
  wins. This is bounded to what is queued at the deploy (*Deploy*).

A sequence number or a `DO UPDATE` design would be needed only to survive R-send, R-replay or R-scale. All three are out of scope
(*Out of scope*).

## Is the reservation atomic with the write? (the issue's *Notes*)

**Yes, by reading the pinned packages, and observed in phase 5.** **No second bug, and no issue filed.** `verification.md` step 5
records one virtual transaction id and one `COMMIT` per request, covering the reservation and the value write.

- `WolverineDefaults.cs:102-103` calls `UseEntityFrameworkCoreTransactions()` and `AutoApplyTransactions()`. In WolverineFx.EntityFrameworkCore
  6.60.0 the parameterless overload is `UseEntityFrameworkCoreTransactions((TransactionMiddlewareMode)0)`, which is **Eager**.
- The policy applies to a chain whose `ServiceDependencies` include a `DbContext` (`EFCorePersistenceFrameProvider.CanApply`).
  `ServiceDependencies` walks the handler's constructor tree recursively (JasperFx 2.97.0 `ConstructorPlan.FindDependencies`). The
  handler reaches `SystemVariablesDbContext` through `VariableValueRequestDedupStore`. `AddDbContextFactory` also registers the context
  type as scoped (EF Core 10 docs), so all dependencies share one instance per message.
- Eager inserts `EnrollDbContextInTransaction` before the handler, which calls `BeginTransactionAsync()` if no transaction exists, and
  rolls back on any exception. The reservation's `ExecuteSqlRawAsync` runs inside that transaction.
- `VariableRepository.SaveAsync` commits through `DbContextOutbox<T>.SaveChangesAndFlushMessagesAsync`, which calls `SaveChangesAsync`
  and then `CommitTransactionAsync` on the **current** transaction (decompiled). The dedup row and the value therefore commit together.
- A set that ends in a refusal (`VariableNotFound` and others) returns without throwing. The middleware's post-processor then commits the
  reservation alone. That is intended: "once reserved, decided exactly once" (spec 296 plan §3.1).
- Spec 296 T122 asked for this to be observed and recorded, and PR #2707 recorded nothing. Spec 522 left it open. Phase 5 recorded it.
  It also showed that comparing `xmin` cannot decide the question. `SaveChanges` runs inside the transaction that Wolverine's Eager
  middleware began, so EF Core wraps the `UPDATE` in its automatic savepoint (`__EFSavePoint`). The value tuple then carries the
  subtransaction's xid, which differs from the dedup row's (one or two above it in phase 5; xids are cluster-wide, so the gap means
  nothing), even though both commit together. The criterion that decides is the
  statement log: the dedup `INSERT` and the `UPDATE` share one virtual transaction id, and one `COMMIT` ends it (plan,
  *Verification*, step 5).

## Deploy

- **Contract.** `Rule` is a trailing optional member. An old SystemVariables ignores the unknown member. A new SystemVariables reads a
  message without it as `Rule = null` (spec 403 measured both under Wolverine's System.Text.Json defaults). **The contract needs no
  deploy order between Automation and SystemVariables.**
- **Schema and binary change together.** SystemVariables' binary and its migration are coupled in both directions, and no
  expand/contract sequence keeps both meanings. The old binary needs a unique index on the three columns, and that index would refuse
  the second rule's row.
  - **Old binary, new schema.** `ON CONFLICT (fab, variable_name, causing_event_identifier)` no longer matches a unique constraint, so
    every value request fails with `42P10`. This happens on an image-only rollback that skips `Down`, or when an old instance overlaps
    the MigrationRunner.
  - **New binary, old schema.** The `INSERT` names `rule_identifier`, which does not exist, so every value request fails with `42703`.
  - **Rollback.** *(Corrected after T019.)* The MigrationRunner only migrates forward (`MigrateAsync` with no target), and an old
    image's runner does not contain this migration, so redeploying old images does not revert it. That is the `42P10` case above.
    A rollback must stop `system-variables`, run `Down` out of band from the new build (`dotnet ef database update
    20261025071806_AddIdempotencyResourceVersion` against `system-variables-db`), and only then start the old binary. A `Down` run
    while the new binary is still up fails every request in between with `42703`.
  - **Both failures are loud, not silent corruption.** Each failing request is logged, and under Wolverine's inherited default it moves
    to the error queue (premise 4, #3438).
  - **Ordering.** The MigrationRunner completes before `system-variables` starts in every environment that exists today: Aspire's
    `WaitForCompletion` (`ServiceDependencies.cs`, via `GateOnMigrations`) and one instance (ADR-0153). No production deployment exists. No rollback policy exists in the ADRs or the constitution,
    and this spec does not write one.
- **In flight.** The type is sent Inline (ADR-0185), so no outbox copy survives a restart. "In flight" means what the broker holds for
  `system-variables` at the deploy, plus dead letters (≤ 14 days, ADR-0189). Such a request keeps today's key (FR-004), with today's
  behaviour.
- **Producer re-run across the deploy.** If an old Automation published a decision without a rule, and a new Automation re-runs the same
  `FabEventIngestedV1`, the second copy carries a rule. It then reserves a different key and is applied again: the same
  absolute value is written a second time, possibly over a newer one. It needs an Automation crash between publish and acknowledge **at** the deploy. Accepted as part of
  R-deploy (code review CR-1: accepted in writing, and the PR cites this bullet).

## User Scenarios & Testing

### User Story 1: Two rules writing one variable on one event both apply, and the later-declared rule's value stays (Priority: P1)

An operator has two Active rules on the same trigger: `rule-a` (created first) sets `oeeLine1` to `50`, and `rule-b` sets it to `75`. One
PLC event matches both. SystemVariables applies both, in that order. `oeeLine1` ends at `75`, and its version advances by two.

**Why this priority**: it is the whole defect, spec 007's US4. One story, one slice.

**Independent test**: the integration test R2 (plan, *Tests*) drives two real rules and one MQTT event through EventIngestion, Automation
and SystemVariables on the Aspire fixture, and reads the value and version back over HTTP. Phase 5 repeats it by hand on a booted stack
and reads the dedup rows from Postgres, and each request's transaction from the statement log.

**Acceptance scenarios**

```gherkin
Scenario: two rules, one variable, one event (the issue; spec 007 US4)
  Given Active rule-a (created first) sets oeeLine1 to 50 on PlcCycleStart
  And Active rule-b (created later) sets oeeLine1 to 75 on PlcCycleStart
  When one matching PlcCycleStart event is ingested in munich
  Then oeeLine1 is 75
  And oeeLine1's version has advanced by exactly 2
  And variable_value_request_dedup holds one row for rule-a and one for rule-b, both naming that event

Scenario: a redelivered request from one rule is still applied once (the dedup must not regress)
  Given rule-a's request for event E has been applied with value 82.5
  When the same request for (munich, oeeLine1, rule-a, E) arrives again carrying 999
  Then oeeLine1 stays 82.5
  And the redelivery is logged as a dedup hit

Scenario: a re-run of the producer is still applied once (why the key is not Metadata.EventIdentifier)
  Given rule-a's request for event E has been applied
  When Automation re-runs E and publishes rule-a's request again under a new Metadata.EventIdentifier
  Then the second copy is a dedup hit

Scenario: a request that names no rule keeps today's key (deploy window)
  Given two requests for (munich, oeeLine1, E) that name no rule
  When both arrive
  Then the first is applied and the second is a dedup hit, exactly as before this change

Scenario: two fabs reacting to one event stay independent (spec 014, unchanged)
  Given requests for oeeLine1 caused by E in munich and in dresden
  When both arrive
  Then both are applied

Scenario: bad request: no fab, or an invalid name (unchanged)
  Given a request that names no fab, or a variable name that does not parse
  When it arrives
  Then it is dropped and logged before any reservation, and consumes no key
```

*Conflict*: the first scenario is the conflict. FR-012 resolves it by fire order.
*Auth*: N/A. No endpoint, scope, token or fab resolution changes. The request crosses the broker under the shared credential, which can
already publish any `SystemVariableValueRequestedV1` with any value, so a forged `Rule` adds no capability.

## Requirements

- **FR-001** `SystemVariableValueRequestedV1` gains a trailing optional member `Guid? Rule = null` (ADR-0073 additive; **no `V2`**). It
  is the identifier of the rule whose action produced the request. It is `null` on a message from a publisher that predates this spec.
- **FR-002** Automation's `RuleActionEffect.SetVariableValue` carries the firing rule's identifier, as `SwitchWallScene` already does.
  `FabEventIngestedV1Handler` publishes it as `Rule`.
- **FR-003** SystemVariables' dedup key becomes `(fab, variable_name, rule_identifier, causing_event_identifier)`. A request that names a
  rule is reserved under that rule.
- **FR-004** A request that names no rule is reserved under the nil UUID. For every row that exists today, that is exactly today's key.
- **FR-005** The reservation stays `INSERT … ON CONFLICT … DO NOTHING`. The table stays insert-only, so spec 522's sweep stays correct
  without an age re-check in its outer `DELETE`. Its tests pass unmodified.
- **FR-006** The reservation keeps its place in the handler: after the fab and name checks, before the set. A request dropped for a
  missing or unusable fab, or an invalid name, still consumes no key.
- **FR-007** The migration adds `rule_identifier UUID NOT NULL DEFAULT` the nil UUID and swaps the primary key, both in one migration.
  The `seen_at` index is untouched. The default stays, so an `INSERT` that omits the column (spec 522's seed helper, a hand-written
  repair) still writes the no-rule key.
- **FR-008** No new log line, and no change to an existing one. The dedup-hit text is characterised and does not name the rule.
- **FR-009** Comments that state the old key, or that call `Metadata.EventIdentifier` the dedup key, are corrected in the lines this
  change touches. Each becomes a short why, with no spec or issue numbers (CLAUDE.md).
- **FR-010** Every new-behaviour test is observed failing first, and the failure is quoted in the PR (ADR-0139). R1 and R2 fail **by
  assertion**. The K-tests cannot compile before their members exist, and that is declared (plan, *Tests*). Existing tests pass
  unmodified, except for the declared edits E1-E3. Revision 2 adds the declared edits E4 and E5 and one characterisation test, K5. Each
  pins behaviour that already holds (plan, *Revision 2*).

## Success criteria

- **SC-001** R1 and R2 fail on unfixed code for the stated reasons and pass after the fix. C1-C7 pass before and after. M1-M4 and M6 each turn
  the named test red.
- **SC-002** Phase 5, on a booted stack: two rules and one event leave the variable at the later rule's value, with its version advanced
  by 2. Two dedup rows name the two rules and the one event. In the statement log, each request's dedup `INSERT` and value `UPDATE`
  share one virtual transaction id and end in one `COMMIT`. Equal `xmin` is not the criterion, because EF Core's savepoint gives the
  `UPDATE` a subtransaction xid. *Met*: `verification.md`, steps 3-5.
- **SC-003** `dotnet build -c Release` is clean, `dotnet format --verify-no-changes` passes on the touched projects, every commit builds on
  its own, and the `integration-shard-coverage` job is green.
- **SC-004** (revision 2) R1 asserts the exact `(fab, variable, rule, causing)` tuples it reserved, and K5 reads back the stored
  `rule_identifier` for a causing event. A transposition at the handler turns R1 red (MR1). A transposition at the store turns K5 red
  (MK5). Both are green on unmutated code. No commit adds a warning beyond 71, and the store's fold brings the count to 70.

## Out of scope (recorded, not fixed)

- **A sequence number, or `ON CONFLICT … DO UPDATE`**, to survive R-replay or R-scale. Neither condition arises under ADR-0124 and
  ADR-0153. A design that needs one would also need a decision.
- **Naming the rule in the dedup-hit log line**: the text is characterised (`ValueRequestRefusalOrderCharacterisationTests.cs:140`).
- **Highlights**: nothing dedupes them (#2214), and that is unchanged.
- **Wall switches**: already keyed on `(rule, causing event)` (spec 296).
- **`wall_switch_request_receipts` retention**: #3334.
- **Retry on failure**: a failed request is dead-lettered on the first failure, by Wolverine's inherited default, and ADR-0113 forbids
  retrying a conflict. Unchanged. Pinning that default is #3438.
- **Send order under a transient send failure (R-send)**: #3439. This includes any Wolverine sending or retry setting.
- **A tie-break for equal `CreatedAt` (R-tie)**: #3440.

## Assumptions

- **A1 [ASSUMPTION]** The RabbitMQ hop preserves the producer's send order **while every send succeeds the first time**: one sending
  agent per endpoint, and sends awaited in order. A transient send failure breaks it, because the failed send is retried in the
  background (R-send, #3439). This is by reading, not decompiled to the channel. R2 and its counterfactual M6 observe the success path
  end to end. Neither observes a failed send.
- **A2** The board gate (#3315 on Project #13) rests on the orchestrator's selection. This agent's token lacks `read:project`, as in
  specs 518 and 522.
- **A3** Rule identifiers are Guid v7 (`RuleIdentifier.New()`), so no real rule collides with the nil UUID used for "no rule".
