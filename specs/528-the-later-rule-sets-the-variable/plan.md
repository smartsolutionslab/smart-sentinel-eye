# Implementation Plan: Two rules setting one variable from one event both apply, and the later one stays

**Spec**: [spec.md](./spec.md) | **Tasks**: [tasks.md](./tasks.md) | **Issue**: #3315 | **Lane**: autonomous (ADR-0144)

**Revision 2** (phase 6): corrections to *§IV*, *Verification* step 5 and *Risks*, and the work in *Revision 2* at the end. Nothing
before that section changes what revision 1 built.

## Summary

`SystemVariableValueRequestedV1` gains a trailing optional `Guid? Rule`. Automation fills it with the rule that fired. SystemVariables
widens its dedup key from `(fab, variable_name, causing_event_identifier)` to `(fab, variable_name, rule_identifier,
causing_event_identifier)`. A request that names no rule is keyed under the nil UUID, which is today's key. The table stays insert-only,
so spec 522's sweep is untouched. Ordering needs no new mechanism: both requests are applied in arrival order, and arrival order is
`createdAt` order under ADR-0088, ADR-0124 and ADR-0153 (spec, *Is "last wins" guaranteed?*).

## Constitution and ADR check

| Rule | Status |
|---|---|
| §II value objects | Not engaged. No domain model changes. `RuleActionEffect` is Application, and already carries `Guid Rule` on `SwitchWallScene`. The contract is `Shared.Contracts`, which is exempt. |
| §III bounded contexts | Automation and SystemVariables change. They meet only through `Shared.Contracts`. No new reference. |
| §IV latency budget | **Event → overlay state.** See *§IV* below. |
| §VI Aspire | No new resource. |
| §VII observability | No new log line or metric (FR-008). |
| ADR-0073 | Additive optional member, so no `V2` (spec 403 precedent). |
| ADR-0088 / ADR-0124 / ADR-0153 | Unchanged. The ordering argument and the atomicity reading rest on them as they stand. |
| ADR-0067 migrations | One hand-written migration, scaffolded empty by `dotnet ef`, like `FabScopeVariableValueRequestDedup`. |
| ADR-0084 metrics | The new store member has 5 parameters, which is one over the advisory limit (S107 is carved out of `TreatWarningsAsErrors`). Accepted: a key type would be a new abstraction for one call site. **Revision 2** folds the store's private `ReserveAsync` into the public rule member (N3). S107 does not report an interface implementation, so the store's warning goes: 71 → 70. The interface member and the handler's private `ReserveAsync` keep theirs (accepted). |
| ADR-0105 guards | `Ensure.That(...)` in the store, as now. |
| ADR-0139 / §Testing | Behaviour-changing, so **red**. R1 and R2 fail by assertion. The K-tests are compile-red and declared as such. **Revision 2 is behaviour-preserving, so characterisation, observed green**: every test it adds or extends pins behaviour that already holds, and each is shown able to fail by a counterfactual (*Revision 2*). |
| ADR-0141 `Option<T>` | No nullable parameter is added. The handler branches on the contract's `Guid?`, and the store has one member per case. |
| New ADR needed? | **No** (spec, *Governing decisions*). |

## Decisions this plan makes, and why each is not architecture

1. **`Rule` on V1, not a `V2`.** ADR-0073's additive case, as spec 403 did. A `V2` would rename the handler, the audit map entry, the
   durable-outbox guard entry and two redaction-coverage entries for no behavioural gain.
2. **Two store members, not one with an optional rule.** `TryReserveAsync(fab, name, causing, ct)` keeps its signature and now means "a
   request that names no rule". `TryReserveAsync(fab, name, rule, causing, ct)` is new. Both are reached from production: a V1 message may
   omit `Rule`. This keeps **every existing call site compiling unchanged**. Those call sites are three store integration tests, spec
   522's sweep test (`VariableValueRequestDedupSweepIntegrationTests.cs:90`) and two test fakes. A single member taking
   `Option<Guid>` would have edited all six, including spec 522's.
3. **The nil UUID means "no rule", and it lives in Infrastructure only.** It is the column's default, so a raw `INSERT` that omits the
   column writes the same key as the no-rule member. Spec 522's `SeedExpiredAsync` (`:109-120`) inserts exactly that way.
4. **`variable_name` and `fab` stay in the key.** Adding a column is the smallest migration, and every existing row then keeps exactly
   its meaning. The rule alone would determine the variable (one action per rule, and an Active rule is not edited in place: spec 007
   Out of scope).
5. **Insert-only stays.** `DO NOTHING`, not `DO UPDATE`. The note on #3315 about adding an age re-check to the sweep's outer `DELETE`
   therefore does not apply.

## Where the change lives

### 1. Foundational: `src/Shared.Contracts/SystemVariables/SystemVariableValueRequestedV1.cs`

```csharp
public sealed record SystemVariableValueRequestedV1(
    string Name,
    string Value,
    DateTimeOffset RequestedAt,
    Guid CausingEventIdentifier,
    EventMetadata Metadata,
    Guid? Rule = null) : IIntegrationEvent;
```

Rewrite the `<summary>` to a short why. Correct the false "idempotent on the (Name, CausingEventIdentifier) pair" claim. State that
`Rule` is the rule whose action produced the request, that the consumer dedups per rule and causing event so two rules on one event both
apply, and that a message from an older publisher carries none. Name no spec or issue numbers.

The record's `Deconstruct` arity moves from 5 to 6. There is **one** production deconstruction:
`SystemVariableValueRequestedV1Handler.cs:44`. In the contract commit it gains a discard (`_`), so that commit builds alone. AuditObservability
reads the record by member access (`V1ResourceMap.Conventions.cs:87`) and passes it whole to `AuditAsync`. Neither changes.

### 2. Automation (`src/Automation/Application/…`)

- `Evaluation/RuleActionEffect.cs`: `SetVariableValue(string Name, string Value, Guid Rule)`. The existing `SwitchWallScene` doc
  comment says "unlike the other two effects, which carry none". Change it so it no longer says that `SetVariableValue` carries none.
- `Evaluation/RuleEvaluator.cs:60-62`: pass `rule.Identifier.Value`, as `:73-77` does for `SwitchWallScene`.
- `EventHandlers/FabEventIngestedV1Handler.cs`:
  - `PublishVariableAsync` (`:157-170`) passes `Rule: setVariableValue.Rule`.
  - The header's third `<para>` (`:29-39`) calls `Metadata.EventIdentifier` "the correct dedupe key". Replace it with at most two
    lines saying that consumers key a request on its rule and causing event, because `Metadata.EventIdentifier` is minted on every run of
    this handler and so cannot tell a re-run from a second rule.
  - Touch no other line.

### 3. SystemVariables Application (`src/SystemVariables/Application/EventHandlers/…`)

`IVariableValueRequestDedupStore.cs` gains the second member. Rewrite the summary to a short why: the key, and why the rule is in it.

```csharp
Task<bool> TryReserveAsync(
    FabIdentifier fab,
    string variableName,
    Guid causingEventIdentifier,
    CancellationToken cancellationToken);

Task<bool> TryReserveAsync(
    FabIdentifier fab,
    string variableName,
    Guid rule,
    Guid causingEventIdentifier,
    CancellationToken cancellationToken);
```

`SystemVariableValueRequestedV1Handler.cs`:

```csharp
var (name, value, _, causingEventIdentifier, metadata, rule) = message;
…
var reserved = await ReserveAsync(fab, name, rule, causingEventIdentifier, cancellationToken);
…
private Task<bool> ReserveAsync(FabIdentifier fab, string name, Guid? rule, Guid causingEventIdentifier, CancellationToken cancellationToken) =>
    rule is { } firingRule
        ? dedup.TryReserveAsync(fab, name, rule: firingRule, causingEventIdentifier: causingEventIdentifier, cancellationToken)
        : dedup.TryReserveAsync(fab, name, causingEventIdentifier, cancellationToken);
```

- The two `Guid`s are passed by **name**, because a transposition compiles.
- The reservation keeps its place (FR-006). `DedupHit` is unchanged (FR-008).
- The summary's "(fab, variableName, causingEventIdentifier) dedup row" becomes the new key. Keep it to a short why.

### 4. SystemVariables Infrastructure (`src/SystemVariables/Infrastructure/…`)

`Persistence/VariableValueRequestDedupStore.cs`: both members go through one private method. *(Revision 2 folds that private method
into the rule member, and the no-rule member calls it with `rule: NoRule`. See* Revision 2, *N3.)*

```csharp
// The column's default, so an INSERT that omits the rule writes the same key.
private static readonly Guid NoRule = Guid.Empty;

const string sql =
    """
    INSERT INTO variable_value_request_dedup (fab, variable_name, rule_identifier, causing_event_identifier, seen_at)
    VALUES ({0}, {1}, {2}, {3}, NOW())
    ON CONFLICT (fab, variable_name, rule_identifier, causing_event_identifier) DO NOTHING;
    """;
```

Keep the summary's sentence naming `VariableValueRequestDedupSweepHostedService`. Update only the key.

`Persistence/Migrations/<timestamp>_RuleScopeVariableValueRequestDedup.cs` (+ `.Designer.cs`). Scaffold it with
`dotnet ef migrations add RuleScopeVariableValueRequestDedup --project src/SystemVariables/Infrastructure --output-dir
Persistence/Migrations`. The table has no entity type, so the scaffold is empty and the model snapshot does not change. The body is
hand-written raw SQL:

- **Up**, in this order:
  1. `ALTER TABLE variable_value_request_dedup ADD COLUMN rule_identifier UUID NOT NULL DEFAULT '00000000-0000-0000-0000-000000000000';`
     On Postgres 11 and later a constant default is a metadata-only change, and every existing row reads as the no-rule key, so no
     backfill is needed.
  2. `DROP CONSTRAINT variable_value_request_dedup_pkey;`
  3. `ADD PRIMARY KEY (fab, variable_name, rule_identifier, causing_event_identifier);`

  Steps 2 and 3 go in the same migration, for the reason `FabScopeVariableValueRequestDedup.cs:71-74` gives.
- **Down**: drop the primary key. Collapse rows that differ only by `rule_identifier` (keep the lowest `ctid`, as
  `FabScopeVariableValueRequestDedup.Down` does). Restore `(fab, variable_name, causing_event_identifier)`, and drop the column.
- Keep `ArgumentNullException.ThrowIfNull(migrationBuilder)`, as the siblings do (generated migrations are exempt from ADR-0105). The
  doc comment is a short why: the key, the nil default, and why the default stays.

`SystemVariablesInfrastructureModule.cs:129-130`: change the comment's key to the new one. No registration changes.

### Not touched

- `VariableValueRequestDedupSweepHostedService.cs`, and the `seen_at` index.
- `Log.cs` in either context.
- AuditObservability, LayoutComposition, AppHost, every Wolverine and outbox setting, and `docs/adr/**`.
- Shard filters: every new test joins a class that is already on a shard (*Tests*).

## Messaging

No new message, route or queue. `SystemVariableValueRequestedV1` stays Inline (ADR-0185) and keeps its entry in `DurableOutboxListTests`
unchanged. The audit payload gains a `rule` member. `AuditContractPropertyShapeTests` accepts `Guid` (`:20`), and
`AuditPayloadRedactionCoverageTests` classifies `string` and `Uri` only, so neither needs an entry.

## Tests

Colour: **red** (behaviour-changing). Ambiguity resolves to red (CLAUDE.md).

### Red by assertion (compile against unchanged production code)

| ID | Where | What | Red today because |
|---|---|---|---|
| **R1** | `tests/SystemVariables.Application.Tests/EventHandlers/SystemVariableValueRequestedV1HandlerTests.cs` | `Two_rules_setting_one_variable_from_one_event_both_apply_and_the_second_value_stays`. Two requests for `(munich, oeeLine1, E)`, rule A with `50` then rule B with `75`, handled in order. Assert that the value is `75`, then that `ReservedByRule` holds 2 entries. | The second request is a dedup hit: the value is `50`. |
| **R2** | `tests/Integration.Tests/Automation/EventReachesItsEffectsTests.cs` (shard-3, already listed) | `Two_rules_setting_one_variable_from_one_event_both_apply_and_the_later_declared_rule_wins`. Define a fresh Number variable at `0` and read its version `v0`. Activate rule-a (`"50"`), **then** rule-b (`"75"`), both on `PlcCycleStart` / `$.payload.cycleTime <= 30`. Publish one event with `plant.PublishAsync("PlcCycleStart", cycleTime: 10)`. Poll, to `EffectDeadline`, until the version has advanced by at least 2 **and** the value is `"75"`. Then assert the version advanced by at least 2 and the value is `"75"`, each with a message naming the last observed pair. | Version advances by 1, and the value is `"50"`. |

**How R1 compiles before the member exists**: each request is built from its **wire shape**. Serialize an anonymous object with
`name`, `value`, `requestedAt`, `causingEventIdentifier`, `metadata` and `rule`, using `new JsonSerializerOptions(JsonSerializerDefaults.Web)`.
Deserialize it into `SystemVariableValueRequestedV1` with the same options. These are camelCase and case-insensitive reads, which is
Wolverine's System.Text.Json default as spec 403 plan §7 measured. Before the fix the unknown `rule` is ignored. After it, `rule` is read.
That is the join this fix crosses, so it is tested at the join. Put it in one private helper,
`FromWire(name, value, causing, rule, metadata)`.

**R2 helpers**: `ActivateRuleAsync` gains a trailing `string valueExpression = "100 - $.payload.cycleTime * 2"`. The default is today's
literal, so every existing call is unchanged. Add one private poll helper beside `WaitForValueAsync` that reads `version` and `value`
from `GET /system-variables/{name}`, or reuse `VariableRequests.VersionAsync` together with `ReadValueAsync`. Poll on a condition
against a wall-clock deadline (§Testing).

### Compile-red ("K"): written in the working tree, compile errors quoted, committed with their fix

| ID | Where | Tests |
|---|---|---|
| **K1** | `tests/Shared.Contracts.Tests/SystemVariableValueRequestedV1Tests.cs` | `An_omitted_rule_is_null`; `JSON_round_trip_preserves_the_rule`; `JSON_without_the_rule_deserializes_with_a_null_rule_and_every_other_field_intact`; `JSON_with_the_rule_deserializes_into_the_five_member_reader_of_before` (a private five-member record, as `CameraAddressChangedV1Tests` does). |
| **K2** | `tests/Automation.Application.Tests/Evaluation/RuleEvaluatorTests.cs` | `Two_set_variable_rules_on_the_same_event_each_carry_their_own_rule_identifier`. Mirrors `:166-189` for `SwitchWallScene`. |
| **K3** | `tests/Automation.Application.Tests/EventHandlers/FabEventIngestedV1HandlerTests.cs` | `The_published_value_request_names_the_rule_that_fired`: `published.Rule.ShouldBe(rule.Id.Value)`. |
| **K4** | `tests/Integration.Tests/SystemVariables/VariableValueRequestDedupStoreIntegrationTests.cs` (shard-1, already listed) | `Two_rules_reserve_the_same_variable_and_causing_event_independently` (true, true); `A_redelivery_from_one_rule_still_does_not_reserve` (true, false); `A_request_naming_a_rule_and_one_naming_none_reserve_independently` (true, true). |

### Characterisation (green before and after; assertions unmodified)

| ID | Tests |
|---|---|
| **C1** | Every existing test in `SystemVariableValueRequestedV1HandlerTests`, including `Second_delivery_with_the_same_causing_event_is_a_no_op` (the no-rule duplicate) and the two-fab cases. |
| **C2** | **New, green on arrival by nature (declared):** `A_redelivery_of_one_rules_request_is_a_no_op_even_under_a_new_message_identifier`. Both copies come from `FromWire`, rule A, causing E, with **different** `Metadata.EventIdentifier`s: `82.5`, then `999`. The value stays `82.5`. This is the issue's warning about `Metadata.EventIdentifier`, pinned. M3 turns it red. |
| **C3** | The three existing `VariableValueRequestDedupStoreIntegrationTests` (no-rule key). |
| **C4** | Spec 522: the four `VariableValueRequestDedupSweepIntegrationTests` and `VariableValueRequestDedupSweepFailureTests`. **Not a line changes.** |
| **C5** | `RuleEvaluatorTests`, including `Conflict_two_rules_writing_the_same_variable_emit_both_in_createdAt_order` (spec, claim 5). |
| **C6** | `ValueRequestRefusalOrderCharacterisationTests`: every assertion. Its messages name no rule, so they still take the no-rule member, and the dedup-hit text at `:140` is unchanged. |
| **C7** | `FabEventIngestedV1HandlerTests`, `FabEventFanOutCharacterisationTests`, the four existing `SystemVariableValueRequestedV1Tests`, the existing `EventReachesItsEffectsTests`, `FirstPublishPerTypeTests`, `AcceptToDecideLatencyTests`, `V1ResourceMapTests`, `AuditPayloadRedactionCoverageTests`, `AuditContractPropertyShapeTests`, `HandlerDeconstructionTests`, `DurableOutboxListTests`, `SystemVariablesRegistrationCharacterisationTests`, `PrimitiveBoundaryTests`, `BoundaryTests`. |

### Declared edits to existing test code (and nothing else)

- **E1** `tests/Automation.Application.Tests/Evaluation/RuleEvaluatorEffectOrderCharacterisationTests.cs:95,98`. The two expected
  `SetVariableValue` effects gain their rule identifier: `setVariable.Id.Value` and `setDevice.Id.Value`. The effect's shape is the
  behaviour that moves. The order, and both log assertions, are untouched. This edit lands in the Automation fix commit.
- **E2** `SystemVariableValueRequestedV1HandlerTests.FakeDedupStore` (`:46-56`) gains `ReservedByRule`
  (`HashSet<(string, string, Guid, Guid)>`) and a public method with the new member's signature that adds to it. The existing member and
  `Reserved` are unchanged. It is additive, so it lands in the red commit: an extra public method compiles before the interface has it,
  and implements it implicitly after.
- **E3** `ValueRequestRefusalOrderCharacterisationTests.RecordingDedupStore` (`:311-322`) gains the same public method, recording
  `"{fab}|{name}|{rule}|{causing}"` and returning `reserves`. It is additive and lands in the red commit.

### Counterfactuals (after green, each reverted, output quoted)

| ID | Mutation | Expected red |
|---|---|---|
| **M1** | The store's rule member writes `NoRule` instead of `rule` | K4 `Two_rules_…` |
| **M2** | The handler always calls the no-rule member | R1 |
| **M3** | The rule path passes `metadata.EventIdentifier` as the causing event | C2 |
| **M4** | The producer publishes `Rule: null` | K3 |
| **M5** | The migration adds the column but keeps the three-column key. Optional: it needs a stack boot; by reading, Postgres answers `42P10` | K4 |
| **M6** | `InMemoryRuleCache.cs:68` sorts descending | R2, at version +2 with `"50"`. This shows that R2 checks the order, not only that both applied. |

## Commit plan (ADR-0030; each commit builds on its own)

1. `test(system-variables): two rules setting one variable from one event both apply (red)`. Contains R1, C2, E2, E3 and R2 with its
   helpers. It builds, and leaves R1 and R2 red until commit 4 ("Builds is not passes", CLAUDE.md).
2. `feat(contracts): a value request names the rule that produced it`. Contains FR-001 and K1, plus the handler's discard at `:44`.
3. `feat(automation): publish the firing rule on a value request`. Contains FR-002, the header comment, K2, K3 and E1. It depends on 2.
4. `fix(system-variables): dedup a value request per rule, so the later rule's value stays`. Contains FR-003 to FR-009, the migration and
   K4. R1 and R2 turn green here. It depends on 2 and is independent of 3.
5. `docs(spec): 528 …`: ticks and the verification note.

## §IV

**Leg: Event → overlay state (≤ 200 ms).** The change sits on this leg because a variable write raises
`VariableValueChangedDomainEvent`. Its handler publishes `ResolvedOverlayTextChangedV3` for each overlay that references the variable.
- Per request: one more UUID in the `INSERT` and a primary key 16 bytes wider. No new round trip.
- Per event with two matching rules: the second write now happens, with its own `ResolvedOverlayTextChangedV3` push. The push is
  versioned, so the kiosk keeps the later one. That is spec 007's intended cost, previously skipped by a defect. The second write is
  serial on the one listener: phase 5 saw it commit 16 ms and 51 ms after the first rule's commit.
- **Phase 5 measured a sub-path, not the leg** (`verification.md`, *Latency*). On two warm events, it took about 105–116 ms from the
  MQTT `PUBLISH` to the later rule's `COMMIT`. That sub-path starts before ingestion, and it stops at the value commit, because no
  overlay referenced the variable, so no `ResolvedOverlayTextChangedV3` was produced. Two clocks are involved (host and the Docker VM).
- **No leg figure is claimed, and §IV's table does not change.** `AcceptToDecideLatencyTests` and `EventReachesItsEffectsTests` run
  unmodified.

## Verification (phase 5)

Run against a booted AppHost, under the lane's stack lock, as in spec 522's `verification.md`. Write the observed values into
`specs/528-the-later-rule-sets-the-variable/verification.md`, and do not reproduce any token or secret.

1. Boot. Wait until `system-variables`, `automation` and `event-ingestion` are Running and healthy.
2. Through the gateway (`http://localhost:5180`), or on each service's own endpoint as the fixture's admin clients do, as the seeded munich admin:
   - `POST /system-variables` `{ name: "p528", type: "Number", initialValue: "0" }`, then `GET /system-variables/p528`. Record `v0`.
   - `POST /rules?fabId=munich` for `p528-a`: `triggerSource "manual"`, `triggerKind "Verify528"`, `predicate "$.payload.n == 1"`,
     `SetVariableValue p528 = "50"`. **Then** do the same for `p528-b` with `"75"`. Publish each with
     `POST /rules/{name}/publish?fabId=munich` and its `If-Match`. Record both rule identifiers from `GET /rules/{name}?fabId=munich`.
   - `POST /events/manual?fabId=munich` `{ deviceId: "verify-528", kind: "Verify528", occurredAt: <now>, payload: { n: 1 } }`.
3. **The value.** `GET /system-variables/p528` returns value `75` and version `v0 + 2`.
4. **The keys.** In `psql` on `system-variables-db`:

   ```sql
   SELECT rule_identifier, causing_event_identifier, xmin, seen_at
     FROM variable_value_request_dedup
    WHERE fab = 'munich' AND variable_name = 'p528'
    ORDER BY seen_at;
   ```

   This returns two rows. Their `rule_identifier`s are p528-a's and p528-b's, in that order, and both share one
   `causing_event_identifier`.
5. **The Notes question, observed.** *(Corrected in revision 2. The criterion was equal `xmin`, and phase 5 found it confounded:
   `verification.md`, step 5.)* Equal `xmin` is not the test. `SaveChanges` runs inside the transaction that Wolverine's Eager
   middleware began, so EF Core wraps the `UPDATE` in its automatic savepoint (`__EFSavePoint`). The value tuple then carries a
   subtransaction xid, which differs from the dedup row's even when both commit together. The test is the statement log:
   - `ALTER SYSTEM SET log_statement = 'all'`, and `log_line_prefix` with `%v` (the virtual transaction id) and `%x`, then
     `pg_reload_conf()`;
   - publish one more matching event;
   - for each request, the dedup `INSERT`, the `SAVEPOINT`/`UPDATE system_variables`/`RELEASE` and one `COMMIT` share **one** `%v`,
     and no `COMMIT` falls between the `INSERT` and the `UPDATE`. The dedup row's `xmin` equals that transaction's top-level xid.
   - Reset both settings with `ALTER SYSTEM RESET` before the stop.

   **If a request's `INSERT` and `UPDATE` carry different `%v`, or a `COMMIT` separates them**, stop. Record the log, and the
   coordinator files a separate, unlabelled bug issue. This spec does not widen.
6. **The deploy shape** (optional): `\d variable_value_request_dedup` shows the four-column primary key and the nil default.
7. Write the §IV line. Cite CI's shard-1 and shard-3 runs (K4, C3, C4, R2) by run id once the PR has them.

Before the fix, steps 3 and 4 show `50`, `v0 + 1` and one row. The red tests already show that, so running it on `develop` is optional.

## Risks

- **R-tie, R-replay, R-scale, R-deploy**: see the spec. Each is residual and named, and none needs a decision now.
- **Primary-key rebuild.** *(Corrected in revision 2, N7.)* It holds an `ACCESS EXCLUSIVE` lock for one index build. MigrationRunner
  runs before `system-variables` starts (ADR-0067, Aspire `WaitForCompletion`).
  - **The bound comes from the sweep.** Spec 522 bounds the table to about a week of firings, but only once its sweep has run on that
    volume. The sweep runs inside `system-variables` (`VariableValueRequestDedupSweepHostedService`), once at start and then hourly.
    That service starts *after* this migration.
  - **An existing volume can be unbounded.** If no build carrying spec 522 has started on it yet, the volume still holds every row
    since the table was created. The rebuild then covers all of them, on Npgsql's default 30 s command timeout (nothing sets
    `CommandTimeout`), and a timeout fails the MigrationRunner. That failure is loud, and the service does not start.
  - **Measured only empty.** Phase 5 measured count 0 and 8.5 ms on a fresh database. The populated case is not measured. No production
    volume exists.
- **Schema and binary coupling** (spec, *Deploy*; CR-2): an old binary against the new key fails every request with `42P10`. A new
  binary against the old table fails with `42703`. Both are loud. The MigrationRunner only migrates forward, so a rollback stops `system-variables`, runs `Down` out of band, then starts the old binary (spec *Deploy*, corrected after T019). Accepted.
- **A swapped `Guid` pair** compiles. The handler passes both by name. *(Corrected in revision 2, N4.)* R1, K4 and C2 pin the
  behaviour around them, but none pins *which* column each `Guid` lands in. A swap keeps every key distinct, so every revision-1 test
  stays green under it. Revision 2's E4 (handler) and K5 (store) pin the mapping.
- **A1** (spec): broker order is by reading, and it holds only while every send succeeds (R-send, #3439). R2 and M6 observe the
  success path end to end.

## Revision 2 (phase 6)

**Source**: `.claude/worktrees/_lane/review_3315.md`, which holds code review CR-1 and CR-2, and backend review I1, I2, N1–N10 and
P1–P3. Also `verification.md`.

**Colour: characterisation, observed green.** No behaviour changes.
- A red test other than a counterfactual is a regression.
- An existing assertion that needs editing means behaviour moved. Block; do not adjust it.
- Red-first is impossible here, because every pin below holds behaviour that is already correct.

### Dispositions

| Finding | Disposition | Task |
|---|---|---|
| I1 | Spec: R-send named. "Absent a transient send failure", and A1 corrected. Follow-up **#3439**. | done in this revision |
| I2 | Spec: "none is registered for SystemVariables", and the three existing policies named. Follow-up **#3438**. | done |
| CR-1 | **Accepted** as R-deploy. The PR cites spec *Deploy*, "Producer re-run across the deploy". | T020 |
| CR-2, N7 | Spec *Deploy*: the schema and the binary change together, and a rollback runs `Down` out of band before the old binary starts (corrected after T019). Plan *Risks* corrected for an existing volume. | done |
| N4 | E4 (handler mapping) and K5 (store mapping). | T013, T014 |
| N10 | E5. | T013 |
| N1, P2 | Comment edits in `src`. | T017 |
| N2 | The twelve `docs/domain` citations. | T017 |
| N3, N9 | Fold the store's private `ReserveAsync`, one parameter per line. | T016 |
| N5, N6, N8 | PR: quote M1 and M6 separately, declare private → internal, N8 accepted. | T020 |
| P1 | Follow-up **#3440**. | — |
| P3 | `verification.md` step 5. Plan *Verification* step 5 and *§IV* corrected. | done |

### N4: the mapping, pinned at each layer (E4 and K5)

**A correction to the revision brief.** R1 runs against `FakeDedupStore`, so swapping the rule and causing columns in
`VariableValueRequestDedupStore` cannot turn R1 red. No revision-1 test catches either swap. A swap keeps every key distinct, so K4,
C3, R2 and R1 all stay green. Each layer therefore needs its own pin.

Why the mapping matters even though deduplication still works under a swap:
- `Down` collapses rows on `(fab, variable_name, causing_event_identifier)`.
- Phase 5 queried the table by column, and operators will too.
- A swapped row misnames its event.

- **E4**: a declared edit to R1 (`Two_rules_setting_one_variable_from_one_event_both_apply_and_the_second_value_stays`). It **adds one
  assertion** after `dedup.ReservedByRule.Count.ShouldBe(2);`, and that line stays as it is. The new assertion: `ReservedByRule`
  equals `{("munich", "oeeLine1", ruleA, causing), ("munich", "oeeLine1", ruleB, causing)}`, ignoring order (it is a `HashSet`).
  No other line of R1 changes.
- **K5**: a new test in `tests/Integration.Tests/SystemVariables/VariableValueRequestDedupStoreIntegrationTests.cs`, which is on
  `shard-1.filter` by class, so the filter is not edited. Name: `A_rule_request_is_stored_under_its_rule_and_its_causing_event`.
  - Reserve through the rule member, with a fresh rule and a fresh causing event.
  - Read the row back with `SqlQueryRaw<Guid>`:
    `SELECT rule_identifier AS "Value" FROM variable_value_request_dedup WHERE fab = {0} AND variable_name = {1} AND causing_event_identifier = {2}`.
    This mirrors `VariableValueRequestDedupSweepIntegrationTests.CountAsync`.
  - Assert a single row, equal to the rule.
  - K4's three tests and C3's three are not touched.

**Counterfactuals.** Revert each one, and quote `git diff --exit-code -- src` after the revert.

| ID | Mutation | Expected |
|---|---|---|
| **MR1-gap** | Before E4, the handler's `ReserveAsync` passes `rule: causingEventIdentifier, causingEventIdentifier: firingRule`. | R1 **green**. This is the gap N4 names. |
| **MR1** | The same mutation, after E4. | R1 red on the tuple assertion. `Failed: 1, Passed: 153, Total: 154`. |
| **MK5** | The store passes `[fab.Value, variableName, causingEventIdentifier, rule]`. | K5 red, because no row matches the causing event. K4 ×3 and C3 ×3 stay green, which shows the gap. `Failed: 1, Passed: 6, Total: 7`. |

### N10: E5 (a declared comment edit)

These are the only two lines that change in `tests/SystemVariables.Application.Tests/EventHandlers/SystemVariableValueRequestedV1HandlerTests.cs`:
- `// Built from the wire shape so it compiles before the contract has a Rule member.` becomes
  `// Built from the wire shape, so the test crosses the JSON join the rule travels over.`
- `// ---- spec 528: the dedup key names the rule ----` becomes `// ---- the dedup key names the rule ----`. The spec number is
  history.

The two older dividers that name spec 014 (`:174`, `:255`) are not this branch's lines and stay.

### N3 and N9: fold the store's reservation (behaviour-preserving)

```csharp
// The column's default, so an INSERT that omits the rule writes the same key.
private static readonly Guid NoRule = Guid.Empty;

public Task<bool> TryReserveAsync(
    FabIdentifier fab,
    string variableName,
    Guid causingEventIdentifier,
    CancellationToken cancellationToken) =>
    TryReserveAsync(fab, variableName, rule: NoRule, causingEventIdentifier: causingEventIdentifier, cancellationToken);

public async Task<bool> TryReserveAsync(
    FabIdentifier fab,
    string variableName,
    Guid rule,
    Guid causingEventIdentifier,
    CancellationToken cancellationToken)
{
    // today's private ReserveAsync body, unchanged: both guards, the SQL, the parameter array, the return
}
```

- The two `Guid`s are passed by name, because a transposition compiles.
- **Covering tests**: K4 (3) and C3 (3), unmodified.
  - *Before*: T009's run at `f05bb8bb` (`_lane/green_3315.txt`, all six passed). It counts as *before* because
    `git diff f05bb8bb 37c561ed -- src tests` is empty. T012 re-quotes that.
  - *After*: T018.
  - K5 runs beside them, but it is N4's pin, not part of N3's before-and-after net.
- **Warnings: 71 → 70.** A `--no-incremental` Release build of `SystemVariables.Infrastructure` at `37c561ed` reports
  `VariableValueRequestDedupStore.cs(30,42): warning S107` on the private method. It reports nothing for the public rule member at
  `:26`, which implements the interface. Folding therefore removes exactly one warning.
  - `IVariableValueRequestDedupStore.cs(42,31)` and `SystemVariableValueRequestedV1Handler.cs(85,36)` stay, as accepted.
- **N9 covers the store's signatures only.** The interface's first member (`:36-37`, two parameters per line) predates this branch and
  stays. Test call sites are accepted (review).

### N1, P2 and N2: comments and citations (no behaviour)

**P2's scope** is the three doc blocks this branch edited that still say "outbox". All three request types are sent Inline
(ADR-0185's table), so an outbox redelivery cannot happen. A duplicate comes from the broker's at-least-once delivery, or from a
re-run of Automation's handler. `SystemVariablesInfrastructureModule.cs:25` describes the outbox that the module really wires, and it
stays.

| File (`src/…`) | Lines at `37c561ed` | Becomes |
|---|---|---|
| `Automation/Application/EventHandlers/FabEventIngestedV1Handler.cs` | 26-27 | `/// all carry the <c>CausingEventIdentifier</c>, so a consumer can recognise a request it has already applied.` |
| same | 31-32 (N1) | `/// <c>Metadata.EventIdentifier</c> is minted on every run of this handler, so it cannot tell a re-run`<br>`/// from a second rule: a consumer that dedups keys on the rule and the causing event. A highlight`<br>`/// consumer keyed on the overlay and the causing event alone would drop a second rule's window.` |
| `SystemVariables/Application/EventHandlers/SystemVariableValueRequestedV1Handler.cs` | 17 | `/// fresh, so a redelivery or a re-run of the producer becomes a no-op.` |
| `SystemVariables/Application/EventHandlers/IVariableValueRequestDedupStore.cs` | 6-12 | `/// Dedup store for the <c>SystemVariableValueRequestedV1</c> handler. The broker delivers at`<br>`/// least once, and Automation may re-run an event, so one request can arrive twice;`<br>`/// <c>(fab, variableName, rule, causingEventIdentifier)</c> is its idempotency key. The rule is`<br>`/// in it because two rules setting one variable from one event share the rest, and both must`<br>`/// apply. A request naming no rule has its own key.` |

**Line counts.**
- The header's two edits net to zero lines. This was checked on a scratch copy: the anchors stay at 41, 156, 157, 174 and 190.
- The handler's summary swaps one line for one line, so `Handle` stays at `:40`.

**N2: the twelve citations** (`FabEventIngestedV1Handler.cs`):

| Doc (`docs/domain/…`) | Line | Cites | Anchor | Becomes |
|---|---|---|---|---|
| `README.md` | 92 | `:48` | `public async Task Handle(` | `:41` |
| `README.md` | 96 | `:180` | `new OverlayHighlightRequestedV1(` | `:174` |
| `README.md` | 104 | `:164` | `new SystemVariableValueRequestedV1(` | `:157` |
| `README.md` | 107 | `:196` | `new WallSceneSwitchRequestedV1(` | `:190` |
| `automation.md` | 93 | `:164` | `new SystemVariableValueRequestedV1(` | `:157` |
| `automation.md` | 94 | `:180` | `new OverlayHighlightRequestedV1(` | `:174` |
| `automation.md` | 95 | `:196` | `new WallSceneSwitchRequestedV1(` | `:190` |
| `automation.md` | 103 | `:48` | `public async Task Handle(` | `:41` |
| `event-ingestion.md` | 162 | `:48` | `public async Task Handle(` | `:41` |
| `layout-composition.md` | 134 | `:180` | `new OverlayHighlightRequestedV1(` | `:174` |
| `layout-composition.md` | 135 | `:196` | `new WallSceneSwitchRequestedV1(` | `:190` |
| `system-variables.md` | 89 | `:163` | `return events.PublishAsync(` in `PublishVariableAsync` | `:156` |

- **Take the numbers from the final file, not from this table.** If the header's final wording changes length, the numbers move with
  it. Check with
  `grep -n "public async Task Handle\|return events.PublishAsync\|new SystemVariableValueRequestedV1(\|new OverlayHighlightRequestedV1(\|new WallSceneSwitchRequestedV1(" src/Automation/Application/EventHandlers/FabEventIngestedV1Handler.cs`.
- The three citations of `SystemVariableValueRequestedV1Handler.cs:40` (`README.md:104`, `automation.md:97`, `system-variables.md:87`)
  stay correct only while `Handle` stays at `:40`. Verify that.
- **Not touched**: `docs/adr/0185-…md:167` cites `FabEventIngestedV1Handler.cs:163, 179, 195`. It was stale before this branch, and the
  lane writes no ADR.

### Commit plan (revision 2; each commit builds on its own)

| # | Commit | Contains | Warnings |
|---|---|---|---|
| 0 | `docs(spec): 528 revision 2 — …` | this artifact | 71 |
| 1 | `test(system-variables): pin which column the rule and the causing event land in` | E4, E5, K5 | 71 |
| 2 | `refactor(system-variables): fold the dedup store's reservation into its rule member` | N3, N9 | **70** |
| 3 | `docs: the dedup comments name the rule and drop the outbox, and the domain docs cite the moved lines` | N1, P2, N2 | 70 |
| 4 | `docs(spec): 528 T012-T019 ticked` | ticks | 70 |

### Gate

- **Unit tests.** The T001 set plus every changed suite, green at T009's counts:
  - `Shared.Contracts.Tests` 127;
  - `SystemVariables.Application.Tests` 154;
  - `SystemVariables.Infrastructure.Tests` 75;
  - `Automation.Application.Tests` 629;
  - `Architecture.Tests` 3316.

  Revision 2 adds no unit test. A rebase onto a newer `develop` may move these counts; recount at the new base.
- **Integration.** `VariableValueRequestDedupStoreIntegrationTests` goes from 6 to **7** with K5. Add R2, and the run is 8.
- **Build.** No new warning beyond 71 in any commit, and 70 from commit 2 on, using the same command as T010.
- **Format.** `dotnet format --verify-no-changes` passes on every touched project.
- **Counterfactuals.** MR1-gap, MR1 and MK5, as predicted.
- **Integration runs.** Only K4, C3, K5 and R2 are needed, and these three runs take **the stack lock**:

  | Run | Task | Filter | Expected |
  |---|---|---|---|
  | A | T014 | `FullyQualifiedName~VariableValueRequestDedupStoreIntegrationTests` | 7/7 |
  | B | T014 | same filter, with MK5 applied | Failed 1 (K5), Passed 6 |
  | C | T018 | `FullyQualifiedName~VariableValueRequestDedupStoreIntegrationTests\|FullyQualifiedName~EventReachesItsEffectsTests.Two_rules_setting_one_variable_from_one_event_both_apply_and_the_later_declared_rule_wins` | 8/8 |

  The unit runs, MR1-gap and MR1 need no lock.
- **The cheaper alternative**, if the coordinator declines K5:
  - Drop T014 and runs A and B.
  - The store's mapping then stays pinned only by the phase-5 observation (step 4, correct at `3d7f9ebf`).
  - The PR must then not claim that a store-side swap is caught.
