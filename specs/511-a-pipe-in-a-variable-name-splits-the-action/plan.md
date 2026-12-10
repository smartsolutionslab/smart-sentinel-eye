# Implementation Plan: A rule's variable name cannot split its stored action

**Spec**: [spec.md](./spec.md) | **Tasks**: [tasks.md](./tasks.md) | **Issue**: #3312 | **Lane**: autonomous (ADR-0144)

## Summary

`RuleAction.SetVariableValue` accepts any non-blank name of up to 64 characters. The converter packs it as `SetVariableValue|name|expr` and
splits at the first `|` on read, so a `|` in the name moves text into the expression. A rule whose expression no longer compiles then
breaks publish (a 500 after commit) and, at startup, the seeder's one catch-all, which keeps every later rule out of the cache.

The fix has three parts:

- `From` refuses what SystemVariables refuses.
- A `FromStored` keeps every existing row loadable.
- The seeder isolates a rule that does not compile, logs it at `Error`, and seeds the rest.

## Constitution and ADR check

| Rule | Status |
|---|---|
| §II value objects | Respected. The invariant moves into the value object's `From` (ADR-0038/0046/0059). `SetVariableValue`'s two strings are its own backing values, which §II exempts. No new state-carrying member. `PrimitiveBoundaryTests` unaffected (static methods). |
| §III bounded contexts | Respected. The grammar is **duplicated** in Automation, not referenced. The parity test lives in `Architecture.Tests`, a test project that already references both domains. No `Shared.Contracts` change. NetArchTest suites unchanged. |
| §IV latency | Leg *Event → overlay state* is where rules evaluate. **Not touched**: the grammar check runs on authoring, `FromStored` on EF materialisation, and the seeder at startup. No figure to re-measure. |
| §VII observability | One new `Error` `[LoggerMessage]` with structured `Rule`, `Name` and `Fab`, and the summary gains `LeftOut` (ADR-0050). |
| §VIII trust boundaries | `POST /rules` is the boundary. The refusal surfaces through the existing `BoundaryParse` → `400 RULE_INVALID_INPUT`. |
| ADR-0036/0047 (no swallowed exceptions) | The seeder's new catch is typed (`AelParseException`) and logs at `Error` with the identifier and the exception. See spec §Design, "Why this is not swallowing". |
| ADR-0105 | `Ensure.That(...).Satisfies(...)`; no bare `throw new ArgumentException` for the precondition. |
| ADR-0141 | No new nullable parameters in Domain or Application. |
| Spec 389 FR-005/FR-008, ADR-0179 | `From`/`FromStored` split reused, and its call-site guards extended. |
| ADR-0139/0144 | Behaviour-changing → **red**. |
| New ADR needed? | **No.** |

## Where the change lives

Bounded context: **Automation**. No other context's production code changes. No contract, AppHost, migration, frontend or Helm change.

| Layer | File | Change |
|---|---|---|
| Domain | `src/Automation/Domain/Rule/RuleAction.cs` | `SetVariableValue.From` adds the grammar; new `SetVariableValue.FromStored`. |
| Infrastructure | `src/Automation/Infrastructure/Persistence/Configurations/RuleConfiguration.cs` | `ParseSetVariableValue` (`:223`) calls `FromStored` instead of `From`. Nothing else. |
| Infrastructure | `src/Automation/Infrastructure/Cache/RuleCacheSeederHostedService.cs` | Per-rule `catch (AelParseException)`, a seeded count and a left-out count. |
| Infrastructure | `src/Automation/Infrastructure/Log.cs` | One new `Error` message; `SeededRuleCache` gains the left-out count. |
| Api | none | `RulesEndpoints.Actions.cs:20-25` already calls `From` inside `BoundaryParse`. |

### Domain: `RuleAction.SetVariableValue`

Invariants after the change:

- **Written through `From` (every write).** The name is not blank, has at most `VariableNameMaximumLength` (64) characters, has a first
  character for which `char.IsLetter` is true, and has every later character satisfying `char.IsLetterOrDigit(c) || c == '_'`. The
  expression is not blank and has at most 4096 characters. Check order: name not blank → name length → **name grammar** → expression not
  blank → expression length. The name is still refused first, as today.
- **Read through `FromStored` (EF read lambda only).** The same checks **without the name grammar**, which is exactly what `From` checks
  at `5a8ce77e`.

Shape, as a sketch (the engineer owns the code; mirror `RtspUrl.From`/`FromStored`/`EnsureStoredInvariants`, `RtspUrl.cs:59-92`):

```csharp
public static SetVariableValue From(string variableName, string valueExpression)   // + Satisfies(IsVariableName, Message)
public static SetVariableValue FromStored(string variableName, string valueExpression)
```

Refusal message, copied from `VariableName.From` (`src/SystemVariables/Domain/Variable/VariableName.cs:23-24`):
`must start with a letter and contain only letters, digits, and underscores`. `Ensure` renders it as
`variableName: <message> (Parameter 'variableName')`.

The predicate is a private copy of `VariableName.IsValidIdentifier` (`VariableName.cs:28-49`). **Copy the code, not the doc comment's
ASCII regex**: the two disagree, and Automation must accept what SystemVariables actually accepts (spec, Out of scope). The parity test R2
is what keeps the copy honest.

A one-line why-comment on `FromStored`, as on `RtspUrl.FromStored`, is allowed: refusing a stored row would make the whole rules query
unloadable. A one-line comment on the converter's split is also allowed: every segment but the last must not contain `|`. No spec or issue
numbers in the source.

### Infrastructure: the seeder

```csharp
// shape only
foreach (var rule in active)
{
    try { cache.Upsert(rule); seeded++; }
    catch (AelParseException exception) { logger.LeftUncompilableRuleOutOfCache(exception, rule.Id, rule.Name, rule.Fab); leftOut++; }
}
logger.SeededRuleCache(seeded, leftOut);
```

- **Catch `AelParseException` only.** `IRuleCache.Upsert` → `CompiledRule.From` → `AelParser.Parse` raises nothing else for stored text.
  The outer `catch (Exception ex) when (ex is not OperationCanceledException)` stays as it is, for the database.
- To keep `StartAsync` within ADR-0084's advisory limits (depth ≤ 3, 30 LOC), the loop may move to a private method. That is shape only,
  and the registration (`AutomationRegistrationCharacterisationTests`: `Singleton IHostedService -> RuleCacheSeederHostedService`) does not
  change.
- Log messages (`src/Automation/Infrastructure/Log.cs`):

  ```csharp
  [LoggerMessage(Level = LogLevel.Error, Message = "Rule {Rule} '{Name}' in fab {Fab} does not compile and was left out of the rule cache; it will not fire until it is archived and recreated.")]
  public static partial void LeftUncompilableRuleOutOfCache(this ILogger logger, Exception exception, RuleIdentifier rule, RuleName name, FabIdentifier fab);

  [LoggerMessage(Level = LogLevel.Information, Message = "Seeded rule cache with {Count} Active rule(s); {LeftOut} left out because they do not compile.")]
  public static partial void SeededRuleCache(this ILogger logger, int count, int leftOut);
  ```

  `RuleIdentifier.ToString()` is the Guid, and `RuleName`/`FabIdentifier` render their value (`StringValueObject.ToString`), so the message
  carries the identifier verbatim, which R5 asserts. No test asserts the old summary text (searched: only `Log.cs:9` contains it).

### Messaging

None. No domain event and no integration event is added or changed. `SystemVariableValueRequestedV1` still carries the decoded name, which
after US1 is always valid under the grammar for a newly authored rule.

### Boundary rules

- Automation references no SystemVariables project (NetArchTest). The grammar is copied, and the parity test (R2) fails the build if the
  two drift.
- `FromStored` is callable only from `RuleConfiguration.cs`, enforced by the extended spec 389 guards (R4).

## Existing data

| Population | Today | After | Why |
|---|---|---|---|
| Rows with grammar-valid names | load, seed, fire | unchanged | – |
| Legacy rows whose name is invalid under the grammar but has no `\|` (`line.state`) | load, seed; SystemVariables drops the effect | unchanged | `FromStored` (FR-003). G2 pins it. |
| Legacy `\|` rows whose split leaves an expression that does not compile (`line\|1` + `1`) | load; publish → 500; seeder aborts at them | load; publish → 500 (follow-up); **seeder leaves them out and logs them** | US2. G4 pins the decoding. |
| Legacy `\|` rows whose split still compiles (`a\|true\|` + `true`) | load, seed, fire against the wrong variable | unchanged | Cannot be told apart from a valid row. Accepted (spec §Design). |

No migration. For a developer who wants to find candidates in a dev volume, an approximate query follows. `[[:alpha:]]` follows the
database locale, so it is a guide, not the grammar:

```sql
SELECT rule_id, fab, name, state, action_packed FROM rules
WHERE action_packed LIKE 'SetVariableValue|%'
  AND split_part(action_packed, '|', 2) !~ '^[[:alpha:]][[:alnum:]_]*$';
```

## Tests

**Colour: red (behaviour-changing).** R-tests must be observed failing on the unfixed code, and their output quoted verbatim in the PR.
G-tests are guards: green before **and** after, and the engineer must leave them unmodified.

### Red

| ID | Test (file → name) | Expected red reason on `5a8ce77e` |
|---|---|---|
| R1 | `tests/Automation.Domain.Tests/Rule/RuleActionTests.cs` → `SetVariableValue_refuses_a_variable_name_SystemVariables_would_refuse` (Theory: `line\|1`, `a\|true\|`, `\|`, `line.state`, `line-1`, `1line`, `_line`, `line 1`). Asserts `ArgumentException` whose `Message` equals `variableName: must start with a letter and contain only letters, digits, and underscores (Parameter 'variableName')`. | `Should.Throw` fails: no exception is thrown, because `From` accepts each name. |
| R2 | **new** `tests/Architecture.Tests/VariableNameGrammarParityTests.cs` → `Automation_accepts_a_variable_name_exactly_when_SystemVariables_does` (Theory: the R1 and G1 rows plus a 65-character name). `accepted(RuleAction.SetVariableValue.From(name, "1")) == accepted(VariableName.From(name))`. | The R1 rows fail with `should be False but was True`. The G1 rows and the 65-character row pass before and after. |
| R3 | **new** `tests/Architecture.Tests/RuleVariableNameEndpointTests.cs`, through `AutomationEndpointHost` (helpers mirrored from `RuleCreateEndpointCharacterisationTests`, which stays untouched) → `Create_refuses_a_variable_name_containing_the_action_separator_and_stores_nothing`: `variableName: "line\|1"`, `valueExpression: "1"`, single-fab caller, no key. Asserts status 400, body `Problem(400, "RULE_INVALID_INPUT", <R1 message>, …)`, and `host.Rules.VerifyNoOtherCalls()`. | Status `201`, not `400`. |
| R4a | `tests/Architecture.Tests/FromStoredCallSiteTests.cs`: extend `Reference` with `SetVariableValue`, `AllowedPaths` and `IsDeclaration` with `src/Automation/Domain/Rule/RuleAction.cs` and `…/Configurations/RuleConfiguration.cs`. Rename `The_two_persistence_configurations_are_the_only_references` to `The_persistence_configurations_are_the_only_references` and add the third path. | The expected list lacks `RuleConfiguration.cs`, because nothing references `SetVariableValue.FromStored` yet. |
| R4b | `tests/Architecture.Tests/FromStoredCallerIlTests.cs`: add a third target, `RuleAction.SetVariableValue` + `"FromStored"`. `IsTarget` already compares by name and declaring type's full name, so restate `Targets` as `(Type, string)` pairs instead of `MethodInfo`s. That compiles before the method exists, and **the probe test in the same class stays green**. Expected callers gain `SmartSentinelEye.Automation.Infrastructure.Persistence.Configurations.RuleActionColumnConverter`. Drop "two" from the test name. | The caller list lacks `…Configurations.RuleActionColumnConverter`, because nothing calls `FromStored` yet. |
| R5 | **new** `tests/Integration.Tests/Automation/RuleCacheSeederIntegrationTests.cs` (`[Collection(AspireCollection.Name)]`, `ResetAutomationAsync` in `InitializeAsync`) → `A_rule_whose_stored_action_does_not_compile_is_left_out_and_every_other_active_rule_is_seeded`. Arrange: three Active rules in `munich` on one trigger, saved one after another: A (valid), B (`RuleAction.SetVariableValue.From("line", "1\|1")`, which is exactly what `line\|1` + `1` decodes to, and which `From` still accepts after the fix), C (valid). Act: `new RuleCacheSeederHostedService(factory, new InMemoryRuleCache(), logger).StartAsync(CancellationToken.None)`, where `factory` is a hand-written `IDbContextFactory<AutomationDbContext>` over the fixture's connection string (the same as `CreateAutomationDbContextAsync`) and `logger` is a private capturing logger. Assert: `LookupActive` holds exactly A and C; exactly one `Error` entry whose message contains B's identifier; no entry containing `Rule cache seeding failed`. | No `Error` names B's identifier: today the only error is `Rule cache seeding failed; …`, which carries none. C is also missing from the cache when the scan returns rows in insertion order (no `ORDER BY`). The log assertion makes the red deterministic. |

R5 needs a shard entry. Append `|FullyQualifiedName~SmartSentinelEye.Integration.Tests.Automation.RuleCacheSeederIntegrationTests.` to
`tests/Integration.Tests/ci-shards/shard-4.filter`; `integration-shard-coverage` fails otherwise. No `Category` attribute.

### Guards (green before and after)

| ID | Test | Pins |
|---|---|---|
| G1 | `RuleActionTests` → `SetVariableValue_accepts_a_letter_led_name_of_letters_digits_and_underscores` (Theory: `oeeLine1`, `x`, `line_1`, `Temperatur_Ofen_ä`, 64 × `a`) | The grammar is not stricter than SystemVariables' code. |
| G2 | `tests/Automation.Infrastructure.Tests/Persistence/Configurations/RuleActionColumnConverterTests.cs` → `A_stored_action_whose_variable_name_predates_the_grammar_still_loads`: `FromColumn("SetVariableValue\|line.state\|1")` has name `line.state`, expression `1` | FR-003. **Goes red if the read path calls `From`.** |
| G3 | same file → `A_value_expression_containing_the_separator_round_trips`: `From("lineAlarm", "$.payload.a > 1 \|\| $.payload.b > 1")` through `ToColumn`/`FromColumn` equals the original | The expression is the last segment, so `\|\|` survives. |
| G4 | same file → `A_row_written_from_a_name_containing_the_separator_decodes_as_it_always_has`: `FromColumn("SetVariableValue\|line\|1\|1")` has name `line`, expression `1\|1` | FR-005: legacy rows still load. US2 handles them, not the converter. |

**Declared fixture change (T007).** `tests/Architecture.Tests/RuleActionBuildCharacterisationTests.cs:34,37` builds an action from
`variableName: "line.state"`, a name FR-001 makes invalid. Change the input and the expected value to `lineState`. The behaviour that test
pins (a `SetVariableValue` request builds a `SetVariableValue` carrying the given name and expression) is unchanged, and the test is green
before and after. `:82` stays: it refuses on the missing expression before `From` runs. It is declared here, at phase 3, so that it is not
an engineer editing a test to reach green.

**Added by the engineer (new member, new test, green).** `RuleActionTests` →
`SetVariableValue_FromStored_reads_back_a_name_the_grammar_refuses`, so Domain's ≥ 90 % gate (ADR-0065) covers `FromStored` from its own
test project. It cannot be written in 4a without a compile error.

### Runs

```sh
dotnet build -c Release
dotnet test tests/Automation.Domain.Tests
dotnet test tests/Automation.Infrastructure.Tests
dotnet test tests/Architecture.Tests --filter "FullyQualifiedName~VariableNameGrammarParity|FullyQualifiedName~RuleVariableNameEndpoint|FullyQualifiedName~FromStored|FullyQualifiedName~RuleActionBuild|FullyQualifiedName~RuleCreateEndpoint|FullyQualifiedName~AutomationRegistration"
dotnet test tests/Integration.Tests --filter "FullyQualifiedName~RuleCacheSeederIntegrationTests"   # needs Docker / the Aspire fixture
```

R5 needs the Aspire stack. If it cannot boot locally, the test-writer reports that verbatim. The red then comes from CI on the test-only
commit (it builds, and its failure is the evidence). **Do not substitute a unit test with a fake database**: ADR-0103, and no in-memory EF
provider exists in this repo.

## Verification (phase 5)

- Dev stack: `POST /rules` (gateway, operator bearer) with `variableName: "line|1"` → 400 with the FR-001 detail. `oeeLine1` → 201
  (SC-002).
- Dev stack: create and publish two valid rules. In pgAdmin (the persistent dev lane), run `UPDATE rules SET action_packed =
  'SetVariableValue|line|1|1' WHERE name = '<one of them>'`. Restart the `automation` resource and read its structured log: one `Error`
  naming that rule's identifier, and the summary `… 1 Active rule(s); 1 left out …`. Fire an event for the other rule and observe the
  variable change (SC-003). Archive the bad rule, then restart: no `Error`.
- §IV: N/A, as above. State it in the PR's latency section with the leg named.

## Risks

- **The engineer wires the grammar into the read path.** G2 goes red, and the IL and source guards (R4) fail if `FromStored` is called
  anywhere else.
- **The grammar copy drifts from SystemVariables.** R2 fails.
- **Seeder test ordering.** Postgres returns heap order without `ORDER BY`. R5's log assertion is order-independent, and its cache
  assertion holds after the fix in any order.
- **R5 runs against the shared fixture database.** `ResetAutomationAsync` deletes rules at the start, as every Automation integration class
  does. The running `automation` service's own cache is never read or affected.
- **Behaviour visible to callers.** Names that `POST /rules` accepted before, such as `line.state` and `line-1`, are now refused. None of
  them could ever be set by SystemVariables, and no seed, e2e spec or scenario in the repository uses one (searched).
