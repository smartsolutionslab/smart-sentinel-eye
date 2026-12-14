# Implementation Plan: Two rules setting one variable from one event both apply, and the later one stays

**Spec**: [spec.md](./spec.md) | **Tasks**: [tasks.md](./tasks.md) | **Issue**: #3315 | **Lane**: autonomous (ADR-0144)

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
| ADR-0084 metrics | The new store member has 5 parameters, which is one over the advisory limit (S107 is carved out of `TreatWarningsAsErrors`). Accepted: a key type would be a new abstraction for one call site. |
| ADR-0105 guards | `Ensure.That(...)` in the store, as now. |
| ADR-0139 / §Testing | Behaviour-changing, so **red**. R1 and R2 fail by assertion. The K-tests are compile-red and declared as such. |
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

`Persistence/VariableValueRequestDedupStore.cs`: both members go through one private method.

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

**Leg: Event → overlay state (≤ 200 ms).**
- Per request: one more UUID in the `INSERT` and a primary key 16 bytes wider. No new round trip.
- Per event with two matching rules: the second write now happens, with its own `ResolvedOverlayTextChangedV3` push. The push is
  versioned, so the kiosk keeps the later one. That is spec 007's intended cost, previously skipped by a defect.
- No figure is re-measured. `AcceptToDecideLatencyTests` and `EventReachesItsEffectsTests` run unmodified.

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
5. **The Notes question, observed.** `SELECT xmin FROM system_variables WHERE fab = 'munich' AND name = 'p528';` equals the `xmin` of
   p528-b's dedup row. Equal means that the reservation and the write committed in one transaction. **If they differ**, stop. Record both
   values, and the coordinator files a separate, unlabelled bug issue. This spec does not widen.
6. **The deploy shape** (optional): `\d variable_value_request_dedup` shows the four-column primary key and the nil default.
7. Write the §IV line. Cite CI's shard-1 and shard-3 runs (K4, C3, C4, R2) by run id once the PR has them.

Before the fix, steps 3 and 4 show `50`, `v0 + 1` and one row. The red tests already show that, so running it on `develop` is optional.

## Risks

- **R-tie, R-replay, R-scale, R-deploy**: see the spec. Each is residual and named, and none needs a decision now.
- **Primary-key rebuild.** It holds an `ACCESS EXCLUSIVE` lock for one index build. MigrationRunner runs before `system-variables` starts
  (ADR-0067), and spec 522 bounds the table to about a week of firings.
- **A swapped `Guid` pair** compiles. The handler passes both by name. R1, K4 and C2 pin the behaviour around them.
- **A1** (spec): broker order is by reading. R2 and M6 observe it end to end.
