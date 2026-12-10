# Feature Specification: A rule's variable name cannot split its stored action

**Feature Branch**: `fix/3312-rule-variable-name-separator`

**Created**: 2026-12-10

**Status**: Ready for plan. No `[NEEDS CLARIFICATION]` markers remain.

**Issue**: #3312. **Lane**: autonomous (ADR-0144), `agent:ready`.

**Input**: "Automation: a '|' in a rule's variable name corrupts the stored action; one bad rule aborts the rule-cache seeder" (#3312).

**Governing decisions**: ADR-0038 and ADR-0046 (a value object guarantees its own validity, in `From`), ADR-0059 and ADR-0105 (`Ensure.That`
inside value objects; the API edge surfaces the `ArgumentException` as a 400), ADR-0099 (AEL, whose `||` operator is why the expression
segment may contain the separator), ADR-0036 and ADR-0047 (validate at trust boundaries; no swallowed exceptions), ADR-0050
(`[LoggerMessage]`, structured fields), ADR-0103 (integration tests run against the Aspire stack), ADR-0139 (red first). The read-path
split between `From` and `FromStored` follows spec 389 FR-005/FR-008, which ADR-0179 records as standing. **No new ADR is needed**: every
choice below reuses one of these.

**Latency budget (§IV)**: rules evaluation *is* on the leg **Event → overlay state (≤ 200 ms)**: `FabEventIngestedV1Handler` →
`RuleEvaluator` → `IRuleCache.LookupActive` (`InMemoryRuleCache.cs:29-33`). **This change does not touch that path.** The grammar check runs
once per `POST /rules`; `FromStored` runs when EF materialises a row, never per event; the seeder runs once at startup. Nothing is added
to evaluation or lookup, so no figure is re-measured.

## The issue's premises, checked (2026-12-10, `origin/develop` at `5a8ce77e`)

Read, not run. Line numbers are on that commit.

| # | Claim in #3312 | Verdict | Evidence |
|---|---|---|---|
| 1 | `RuleAction.SetVariableValue.From` checks only length | **True** | `src/Automation/Domain/Rule/RuleAction.cs:36-45`: not-null-or-whitespace and at most 64 characters for the name, the same for the expression (4096). Nothing about characters. The record is `SetVariableValue(string VariableName, string ValueExpression)` (`:31`). No separate value object holds the name. |
| 2 | Persisted as `SetVariableValue\|name\|expr` | **True** | `src/Automation/Infrastructure/Persistence/Configurations/RuleConfiguration.cs:179`, in the `text` column `action_packed` (`:85-91`). |
| 3 | Read back by splitting on the first `\|` | **True** | `RuleConfiguration.cs:199` splits the tag off at the first `\|`; `:218-223` splits the remainder at its first `\|` into name and expression. |
| 4 | `POST /rules` with `variableName: "line\|1"` returns 201 | **True** | `RulesEndpoints.cs:195` parses through `BoundaryParse`; `RulesEndpoints.Actions.cs:20-25` calls `From`, which accepts it; `CreateRuleCommandHandler.cs:50-80` parses the *authored* expression `1`, which compiles; the rule is saved. |
| 5 | On reload the action is name `line`, expression `1\|1` | **True** | Stored `SetVariableValue\|line\|1\|1`; `:218` splits at the first `\|`. `From("line", "1\|1")` accepts it, because the domain does not parse AEL. |
| 6 | Publish commits Active, then `cache.Upsert` throws `AelParseException` (500, rule stays Active) | **True, by reading** | `PublishRuleCommandHandler.cs:39-45`: `Publish`, `SaveAsync`, then `Upsert` → `InMemoryRuleCache.cs:59` → `CompiledRule.cs:60` `AelParser.Parse("1\|1")` → `AelLexer.cs:191-194` throws `expected '\|\|'`. The endpoint does not catch it. |
| 7 | On restart the seeder's single catch-all aborts at that row; every Active rule after it stays out of the cache | **True, with three refinements** | `RuleCacheSeederHostedService.cs:31-51`. (a) Rules iterated **before** the bad row *are* seeded, so `Log.cs:12`'s "cache will start empty" is wrong. (b) The query has no `ORDER BY` (`:36-39`), so *which* rules are lost is not stable across restarts. (c) **Only the cache is affected; the service keeps running.** `StartAsync` returns normally and the host serves every endpoint. The lost rules fire again only if each is re-published: `Rule.Publish` is a no-op on an Active rule (`Rule.cs:101-104`), but the handler still calls `Upsert`. |
| 8 | *(not in the issue)* The corruption can be silent | **True, by reading; contrived** | A name whose tail ends in `\|` makes a `\|\|` at the join. `a\|true\|` with expression `true` is stored as `SetVariableValue\|a\|true\|\|true` and reads back as name `a`, expression `true\|\|true`, which compiles. That rule targets a different variable, and nothing reports it. |
| 9 | *(asked)* Any other separator problem in the same format | **None** | Every other segment comes from an alphabet without `\|`: the tags are constants, the Guids are written `"D"`, the duration is an invariant `int`, and the targets are the literals `Next`/`Layout`. The expression is the **last** segment, so its `\|\|` survives the first-`\|` split. The name is the **only** free text that is not last. |
| 10 | *(asked)* Encoding | **One observation, not a separator issue** | PostgreSQL `text` cannot hold U+0000. An expression carrying it inside an AEL string literal would fail the insert with a 500, which is loud and not corrupt, and the same holds for every text column in the system. This is known PostgreSQL behaviour and was not reproduced here. Out of scope. |
| 11 | *(asked)* Does another context read the stored format? | **No** | `action_packed` is read only by `RuleActionColumnConverter` (a grep for the column or the converter outside `specs/` and `docs/` finds only it, the migrations, and its tests). SystemVariables receives the **decoded** name through `SystemVariableValueRequestedV1.Name` (`FabEventIngestedV1Handler.cs:157-171`). It re-validates it with its own `VariableName.From` and drops anything invalid with a log (`SystemVariableValueRequestedV1Handler.cs:115-130`). Its class comment already assumes "a typo at authoring time should already have been caught at `POST /rules`" (`:20-24`), and today it is not. No contract carries the packed action. |
| 12 | *(asked)* Can rows holding `\|` already exist? | **Yes, in development volumes; no production data exists** | Nothing has refused them since spec 007's `InitialAutomation` migration. The developer lane keeps Postgres on a persistent data volume (`src/AppHost/DeveloperLanePersistence.cs:20-25`). There is no production deployment (ADR-0118). The seeded scenarios (`inspection_last_defect`), the e2e specs (`oeeLine1`) and the integration tests all use names that are valid under the grammar. |

## Design decision

**Refuse at the value object; keep the read path as lenient as it is; isolate per rule in the seeder.**

1. **`RuleAction.SetVariableValue.From` refuses any name SystemVariables would refuse.** It mirrors `VariableName.From`
   (`src/SystemVariables/Domain/Variable/VariableName.cs:18-49`): the name starts with a letter and continues with letters, digits or
   `_`, up to 64 characters, and the refusal message is the same. `|` is one of the characters refused, and so is every other character
   that could be reserved now or later. This is the trust boundary: `POST /rules` already turns the `ArgumentException` into
   `400 RULE_INVALID_INPUT` (`BoundaryParse`). The grammar copies **SystemVariables' code**, which uses `char.IsLetter` and accepts
   Unicode letters. It does not copy the ASCII regex in that type's doc comment, because "a name SystemVariables accepts" is the invariant
   that matters, and an Architecture test pins the two together (plan §Tests R2).
2. **A new `RuleAction.SetVariableValue.FromStored` reads rows back with today's invariants only** (not blank, at most 64 characters for
   the name, not blank and at most 4096 for the expression). The converter's read lambda switches to it. Otherwise every legacy row whose
   name is not valid under the grammar (`line.state`, `line-1`) would throw during EF materialisation. That throw would fail the whole
   query, which means `GET /rules`, publish, archive, and the seeder all at once. That is worse than the defect. This is the same split as
   `RtspUrl.From` and `RtspUrl.FromStored` (`src/CameraCatalog/Domain/Camera/RtspUrl.cs:59-92`), and the spec 389 FR-008 guard tests are
   extended so `FromStored` cannot become a write path.
3. **The seeder catches `AelParseException` per rule.** It logs the rule at `Error` with its identifier, name and fab, attaches the parse
   error as the exception, states that the rule will not fire, and goes on with the rest. The existing catch-all stays for a database
   failure.

**Why this is not swallowing (ADR-0036, ADR-0047).** The catch is typed to the one exception a stored rule can raise while compiling. It
sits at a known data boundary (rows read from storage at startup). Its consequence is written at `Error` with everything needed to find
and fix the row: identifier, name, fab and position. Skipping that one rule is the documented outcome. Nothing is hidden or retried, and
nothing continues on a false assumption.

**Rejected alternatives**

- *Escape `|` in the serialiser.* New rows would be written in a different form from old rows, so a reader would need a version tag. That
  is a format migration in disguise. It would also preserve names SystemVariables refuses, so the rule could still never take effect.
- *Move to a structured format (`jsonb` or columns).* This would need a migration that rewrites every row, including ambiguous legacy rows
  it cannot decode correctly either. After decision 1 the packed format is unambiguous, because every segment but the last is drawn from
  an alphabet without `|`. Worth revisiting only if a variant ever needs two free-text fields.
- *A data migration to repair legacy rows.* It is impossible: `SetVariableValue|a|b||c` is byte-identical for the valid rule (`a`,
  `b||c`) and the corrupt one (`a|b|`, `c`). There is also no production data to repair.
- *Validate only at the API edge, as the issue suggests.* That would leave the domain accepting a name its own storage format cannot hold.
  The house rule is that the value object guards itself in `From` (ADR-0038/0059), and the API edge already surfaces that guard.
- *A context-local `VariableName` value object.* This would reshape `SetVariableValue` across about 40 call sites, the evaluator and the
  DTO mapping, for no behavioural gain. The composite value object already owns the invariant, and §II exempts a value object's own backing
  values.

**Existing rows, decided.** No migration. Legacy rows decode exactly as before (`FromStored`), so loading never fails where it did not fail
before. An Active row that does not compile is left out of the cache at startup and logged. The operator's remedy is to archive it, which
works because the row loads, and recreate it with a valid name. A contrived row that compiles after the split (premise 8) cannot be told
apart from a valid one. It is **accepted**: no production data exists, and the name its author intended was never one SystemVariables
would have applied.

## User Scenarios & Testing

### User Story 1: A variable name SystemVariables would refuse is refused when the rule is authored (Priority: P1)

An operator authoring a `SetVariableValue` rule gets a 400 naming the grammar when the variable name could never be set, including a name
containing `|`. Nothing is stored. Rules already stored keep loading as they do today.

**Why this priority**: it stops new corruption at its only entry point. It is the defect itself.

**Independent test**: in-process, `POST /rules` through `AutomationEndpointHost` with `variableName: "line|1"` answers 400 and stores
nothing. End to end, the same request through the gateway on the dev stack answers 400, and `oeeLine1` answers 201.

```gherkin
Scenario: a valid variable name is accepted (happy)
  Given an operator holding sse.rules.write who belongs to fab munich only
  When they POST /rules with actionType "SetVariableValue", variableName "oeeLine1" and valueExpression "100 - $.payload.cycleTime * 2"
  Then the response is 201
  And GET /rules/{name} shows variableName "oeeLine1" and the expression exactly as written

Scenario: a variable name containing the action separator is refused (bad request)
  When they POST /rules with variableName "line|1" and valueExpression "1"
  Then the response is 400 with title "RULE_INVALID_INPUT"
  And the detail is "variableName: must start with a letter and contain only letters, digits, and underscores (Parameter 'variableName')"
  And no rule is stored

Scenario Outline: every name SystemVariables refuses is refused (bad request)
  When they POST /rules with variableName "<name>" and a valid valueExpression
  Then the response is 400 with title "RULE_INVALID_INPUT"
  Examples:
    | name       |
    | a\|true\|  |
    | line.state |
    | line-1     |
    | 1line      |
    | _line      |
    | line 1     |

Scenario: a value expression may still contain the separator (must not regress)
  When they POST /rules with variableName "lineAlarm" and valueExpression "$.payload.a > 1 || $.payload.b > 1"
  Then the response is 201
  And the stored action reads back with exactly that name and expression

Scenario: the rule name is already taken in the fab (conflict, unchanged)
  Given a non-archived rule named "line-alarm" in fab munich
  When they POST /rules named "line-alarm" with variableName "oeeLine1"
  Then the response is 409 with title "RULE_NAME_TAKEN"

Scenario: a caller without the write scope (auth, unchanged)
  Given a caller holding sse.rules.read only
  When they POST /rules with variableName "line|1"
  Then the response is 403 and the body is never parsed

Scenario: a stored rule whose variable name predates the grammar still loads (must not regress)
  Given a stored rule whose action_packed is "SetVariableValue|line.state|1"
  When the operator reads it with GET /rules/{name}
  Then the response is 200 with variableName "line.state"
  And archiving it with the current If-Match succeeds
```

### User Story 2: One rule that does not compile no longer keeps the others out of the cache (Priority: P2)

When Automation starts, every Active rule that compiles is in the rule cache. A stored rule that does not compile is left out, named in an
`Error` log, and does not stop any other rule from firing.

**Why this priority**: it is the blast radius of the defect. After US1 no new row can cause it through the API, but legacy development
rows and any future AEL grammar change still can.

**Independent test**: an Aspire-fixture integration test plants three Active rules, the middle one decoding to `("line", "1|1")`. It runs
the seeder in-process against the fixture's Postgres and asserts that the two good rules are in the cache and that one `Error` names the
bad rule's identifier. End to end: plant the row on the dev stack, restart the `automation` resource, read the structured log, and fire an
event for a good rule.

```gherkin
Scenario: one Active rule's stored action does not compile (the failure)
  Given Active rules A, B and C, and B's stored action reads back as SetVariableValue "line" = "1|1"
  When the Automation service starts
  Then A and C are in the rule cache
  And B is not
  And exactly one Error log names B's rule identifier, its name and its fab, and says it will not fire until archived and recreated
  And the startup summary reports 2 rules seeded and 1 left out

Scenario: every Active rule compiles (happy, unchanged)
  Given Active rules A and C, both valid
  When the Automation service starts
  Then both are in the rule cache and no Error is logged

Scenario: the database is unavailable at startup (unchanged)
  Given the rules table cannot be read
  When the Automation service starts
  Then the existing "Rule cache seeding failed" Error is logged and the host keeps running

Scenario: the left-out rule is archived (remedy)
  Given B was left out at startup
  When the operator archives B with its current If-Match
  Then the response is 200 and the next start logs no Error for B
```

*Auth*: N/A for US2. It runs at startup with no caller.

### Edge cases

- **A legacy row whose name is invalid under the grammar but whose expression compiles** (`line.state`). It loads, is seeded and fires.
  SystemVariables drops the effect and logs it (`SystemVariableValueRequestedV1Handler.cs:127`), as it does today. Unchanged and out of
  scope.
- **A legacy corrupt row in Draft.** Publishing it still answers 500 and leaves it Active but not in the cache (premise 6). After US1 the
  API cannot produce such a row. **Follow-up**, below.
- **A row that cannot be materialised at all** (a malformed tag, a bad Guid). The query fails as a whole and the existing catch-all logs
  it. The API cannot produce such a row, so it is out of scope and not changed.
- **`new RuleAction.SetVariableValue(...)` or `with { VariableName = … }` bypassing `From`.** Every `RuleAction` variant has always
  allowed this through its positional constructor. Production code does not do it. Out of scope.

## Requirements

- **FR-001** `RuleAction.SetVariableValue.From` MUST refuse a variable name that SystemVariables' `VariableName.From` refuses. It MUST
  throw `ArgumentException` with the message `variableName: must start with a letter and contain only letters, digits, and underscores`,
  which `Ensure` renders with ` (Parameter 'variableName')`. The name is checked before the expression, as today.
- **FR-002** `POST /rules` MUST answer `400 RULE_INVALID_INPUT` with that detail, store nothing and reserve no idempotency key. No new
  error code is introduced.
- **FR-003** A new `RuleAction.SetVariableValue.FromStored(variableName, valueExpression)` MUST apply exactly the invariants `From`
  applies at `5a8ce77e` and not the FR-001 rule. `RuleActionColumnConverter`'s read path MUST call it. **Loading MUST never throw for a
  row today's rules accepted.**
- **FR-004** `FromStored` MUST be referenced only from `RuleConfiguration.cs`. This is enforced by extending
  `FromStoredCallSiteTests` and `FromStoredCallerIlTests` (spec 389 FR-008).
- **FR-005** The packed format, the column and the migrations MUST NOT change. Legacy rows MUST decode byte-for-byte as before.
- **FR-006** The rule-cache seeder MUST seed every Active rule that compiles. A rule whose predicate or value expression throws
  `AelParseException` MUST be left out of the cache and logged at `Error` with its rule identifier, name and fab, with the exception
  attached. The startup summary MUST report the numbers seeded and left out. The existing catch-all for anything else is unchanged.
- **FR-007** Automation MUST accept exactly the variable names SystemVariables accepts. This is pinned by a parity test in
  `Architecture.Tests` that references both domains. No production project reference is added (§III).
- **FR-008** The red tests MUST be observed failing on the unfixed code and quoted verbatim in the PR (ADR-0139).

## Success criteria

- **SC-001** R1–R5 (plan §Tests) are red before the fix and green after. G1–G4 and every pre-existing test pass, unmodified apart from the
  one declared fixture change (plan §Tests, T007).
- **SC-002** On the dev stack, `POST /rules` with `variableName: "line|1"` answers 400 with the FR-001 detail.
- **SC-003** On the dev stack, with a planted Active row decoding to `("line", "1|1")`, a restart of `automation` logs one `Error` naming
  that rule's identifier, and an event matching another Active rule still produces its effect.

## Out of scope, and follow-ups worth filing

- **Publish commits before it compiles** (`PublishRuleCommandHandler.cs:39-45`): a stored rule that does not compile becomes Active but
  not cached, and the caller gets a 500. After US1 only legacy development rows or a future AEL grammar change can reach this. The fix is
  to compile before committing.
- **SystemVariables' own grammar disagrees with itself**: the `VariableName` doc comment and spec 005 FR-001 say ASCII
  (`^[A-Za-z][A-Za-z0-9_]{0,63}$`), the code accepts Unicode letters (`char.IsLetter`), and `apps/shared/src/api/systemVariables.schema.ts`
  uses the ASCII regex. This spec follows the code, and the parity test will force Automation to follow whatever SystemVariables decides.
- **Client-side grammar in the rule dialog** (`apps/shared/src/api/rules.schema.ts:31` checks only the length). This is UX only: the dialog
  already shows the server's problem detail (`RuleDialog.tsx:382`).
- **Structured action storage.** Only when a variant needs a second free-text field.
- **U+0000 in any text column** (premise 10).
