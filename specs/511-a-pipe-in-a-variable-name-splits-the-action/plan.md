# Implementation Plan: A rule's variable name cannot split its stored action

**Spec**: [spec.md](./spec.md) | **Tasks**: [tasks.md](./tasks.md) | **Issue**: #3312 | **Lane**: autonomous (ADR-0144)

## Summary

`RuleAction.SetVariableValue` accepts any non-blank name of up to 64 characters. The converter packs it as `SetVariableValue|name|expr` and
splits at the first `|` on read, so a `|` in the name moves text into the expression. A rule whose expression no longer compiles then
breaks publish (a 500 after commit) and, at startup, the seeder's one catch-all, which keeps every later rule out of the cache.

The fix has three parts:

- `From` refuses what SystemVariables refuses.
- A `FromStored` reconstructs the decoded text and checks nothing about it, so every row any version of the write path stored loads.
- The seeder isolates a rule that does not compile, catching `AelParseException` and nothing else. It logs the rule at `Error` and
  seeds the rest.

**Revision 2.** Revision 1's `FromStored` kept today's invariants. The adversarial pass showed that rows the old write path stored
decode to a blank name or an over-long expression, which those invariants refuse. That fails the whole query (spec, "Revision 2, and
why"). Changed below: the `FromStored` contract, the seeder's catch (now stated exactly), the existing-data table, and new tests R6, R7a,
R7b, G5 and G6. The adversary's tests are now indexed here as A1–A4.

## Constitution and ADR check

| Rule | Status |
|---|---|
| §II value objects | Respected. The invariant moves into the value object's `From` (ADR-0038/0046/0059). `SetVariableValue`'s two strings are its own backing values, which §II exempts. No new state-carrying member. `PrimitiveBoundaryTests` unaffected (static methods). `FromStored` is reconstitution, not creation, as `RtspUrl.FromStored` already is. Every write still goes through `From`, and R4 enforces that. |
| §III bounded contexts | Respected. The grammar is **duplicated** in Automation, not referenced. The parity test lives in `Architecture.Tests`, a test project that already references both domains. No `Shared.Contracts` change. NetArchTest suites unchanged. |
| §IV latency | Leg *Event → overlay state* is where rules evaluate. **Not touched**: the grammar check runs on authoring, `FromStored` on EF materialisation, and the seeder at startup. No figure to re-measure. |
| §VII observability | One new `Error` `[LoggerMessage]` with structured `Rule`, `Name` and `Fab`, and the summary gains `LeftOut` (ADR-0050). |
| §VIII trust boundaries | `POST /rules` is the boundary. The refusal surfaces through the existing `BoundaryParse` → `400 RULE_INVALID_INPUT`. |
| ADR-0036/0047 (no swallowed exceptions) | The seeder's new catch names `AelParseException` only, the complete failure type of compilation, and logs at `Error` with the identifier and the exception. Anything else still fails seeding loudly through the unchanged catch-all, and G5 pins that. See spec §Design, "Why this is not swallowing". |
| ADR-0105 | `Ensure.That(...).Satisfies(...)`; no bare `throw new ArgumentException` for the precondition. |
| ADR-0141 | No new nullable parameters in Domain or Application. |
| Spec 389 FR-005/FR-008, ADR-0179 | The `From`/`FromStored` split is reused, and its call-site guards are extended. FR-005's principle, that hydration never throws for a row the write path accepted, is kept. Its *means* differ: `RtspUrl`'s column holds the validated value, so it keeps today's invariants. This column is a lossy split, so no content invariant survives it (spec §Design 2). The principle is not new, so no ADR. |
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
- **Read through `FromStored` (EF read lambda only), revised in revision 2.** `Ensure.That(variableName).IsNotNull()` and
  `Ensure.That(valueExpression).IsNotNull()`, then `new SetVariableValue(variableName, valueExpression)`. There is **no** blank check,
  no length check and no grammar. The decoded name may be `""` or whitespace, and the decoded expression may be up to 4160 characters
  (spec §Design 2). Do not factor a shared "stored invariants" helper out of `From` the way `RtspUrl` does: this type has no stored
  invariants to share.

Shape, as a sketch (the engineer owns the code):

```csharp
public static SetVariableValue From(string variableName, string valueExpression)   // + Satisfies(IsVariableName, Message)
public static SetVariableValue FromStored(string variableName, string valueExpression)   // IsNotNull ×2, nothing else
```

Refusal message, copied from `VariableName.From` (`src/SystemVariables/Domain/Variable/VariableName.cs:23-24`):
`must start with a letter and contain only letters, digits, and underscores`. `Ensure` renders it as
`variableName: <message> (Parameter 'variableName')`.

The predicate is a private copy of `VariableName.IsValidIdentifier` (`VariableName.cs:28-49`). **Copy the code, not the doc comment's
ASCII regex**: the two disagree, and Automation must accept what SystemVariables actually accepts (spec, Out of scope). The parity test R2
is what keeps the copy honest.

A why-comment of one or two lines on `FromStored`, as on `RtspUrl.FromStored`, is allowed. Its substance: rows written before the name
grammar decode lossily (a blank name, an expression over its limit), and refusing one would make the whole rules query unloadable, so
nothing is checked here and a rule is judged when it is compiled. A one-line comment on the converter's split is also allowed: every
segment but the last must not contain `|`. No spec or issue numbers in the source.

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

- **Catch `AelParseException` only.** Not `Exception`, not `ArgumentException`, and not a filter over a base type. The evidence that this
  list is complete:
  - `InMemoryRuleCache.Upsert` guards `rule` (never null here) and returns early for a non-Active rule. It then calls `CompiledRule.From`.
  - `CompiledRule.From` reads `Predicate.Value` and, for `SetVariableValue`, `ValueExpression`, and parses each with `AelParser.Parse`
    (`CompiledRule.cs:55-63`). **It never reads `VariableName`**, so a blank decoded name raises nothing here.
  - Every refusal in `AelLexer` and `AelParser` is `throw new AelParseException(…)`. Numbers go through `long.TryParse` and
    `decimal.TryParse` and are rethrown as `AelParseException` (`AelLexer.cs:278-296`). An empty or blank expression reaches
    `ParsePrimary`'s default branch, which is also `AelParseException`.
  - `Upsert` is synchronous and takes no `CancellationToken`, and `AelParseException : Exception`. The per-rule catch therefore cannot
    catch `OperationCanceledException`, and no `when` filter is needed or wanted.

  The outer `catch (Exception ex) when (ex is not OperationCanceledException)` stays as it is. It still handles the database, and
  anything unexpected from `Upsert`. G5 pins that, and A4 pins the database outage and cancellation.
- **For the record, what a blank decoded name does after the fix.** If its expression compiles, the rule is seeded. When it fires,
  `RuleEvaluator.cs:57-63` copies `""` into `RuleActionEffect.SetVariableValue`, and `FabEventIngestedV1Handler` publishes
  `SystemVariableValueRequestedV1(Name: "")`. SystemVariables' `VariableName.From` throws `ArgumentException`, which its handler catches,
  logs as `InvalidVariableName` and drops (`SystemVariableValueRequestedV1Handler.cs:115-130`). That is the existing path for
  `line.state`. Nothing in Automation is added to it (spec FR-009).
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
| Legacy rows whose decoded name is blank (`\|`, `\|x`, ` \|x`, `\t\|x` + `1`) | **do not load.** Materialisation throws, which fails the seeder query (empty cache), `GET /rules` for the fab (500), `GET /rules/{name}`, archive and dry-run of that rule (500) | load. Listed, read and archivable; dry-run answers 400 with the parse error; **the seeder leaves them out and logs them** | `FromStored` without invariants (FR-003), FR-009, US2. A1 pins the decoding, R6 the seeder, R7a and R7b the API. |
| Legacy rows whose decoded expression passes 4096 (`a\|` + 62 × `b`, a 4096-character expression) | do not load, as above | as above | As above. A1 pins it. |
| Legacy rows whose decoded name is blank and whose split still compiles (`\|true\|` + `true`) | do not load, as above | load, seed, and fire. SystemVariables refuses `""` and logs it on every effect; the effect's audit message fails as well (spec, "Corrected at review") | Accepted, the same as `line.state` (spec §Design). G6 pins that compilation ignores the name. |

No migration. For a developer who wants to find candidates in a dev volume, an approximate query follows. `[[:alpha:]]` follows the
database locale, so it is a guide, not the grammar:

```sql
SELECT rule_id, fab, name, state, action_packed FROM rules
WHERE action_packed LIKE 'SetVariableValue|%'
  AND split_part(action_packed, '|', 2) !~ '^[[:alpha:]][[:alnum:]_]*$';
```

The query also finds the blank-name rows, because `''` and whitespace do not match the pattern.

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

### Red, added in revision 2 (test-writer, second 4a pass, on top of `029569c8`)

Each must compile against `029569c8`. Each plants the legacy row through the record's **positional constructor**,
`new RuleAction.SetVariableValue("|", "1")`. That is exactly what the old `From` returned, and `ToColumn` writes it as
`SetVariableValue|||1`, as A1 does. A1 shows the planted text is the legacy text: it packs, and it round-trips after the fix. Plant with
`Rule.Create(…)` + `Publish` + save through `aspire.CreateAutomationDbContextAsync()`, as R5's helpers do, mirrored and not shared.
R5's file is not edited.

| ID | Test (file → name) | Expected red reason at `029569c8` |
|---|---|---|
| R6 | **new** `tests/Integration.Tests/Automation/RuleCacheSeederIsolationIntegrationTests.cs` (`[Collection(AspireCollection.Name)]`, `ResetAutomationAsync` in `InitializeAsync`) → `A_rule_stored_from_a_name_beginning_with_the_separator_is_left_out_by_identifier_and_every_other_active_rule_is_seeded_and_counted`. Arrange: three Active rules in `munich` on one trigger: A (`oeeLine1`, `100`), B (positional `("\|", "1")`), C (`oeeLine2`, `200`). Act: `new RuleCacheSeederHostedService(factory, new InMemoryRuleCache(), logger).StartAsync(CancellationToken.None)`, with a hand-written factory and a capturing logger that **also records the exception** (as A4's does). Assert, in this order: (1) exactly one `Error` whose message contains B's identifier, and the assertion's custom message lists every `Error` with its exception's message; (2) no `Error` contains `Rule cache seeding failed`; (3) `LookupActive` holds exactly A and C; (4) exactly one `Information` entry contains `with 2 Active rule(s); 1 left out`. | (1) fails, `should be 1 but was 0`, and the custom message shows the only error: `Rule cache seeding failed; …` with `variableName must not be null or whitespace. (Parameter 'variableName')`. EF materialisation throws, so the whole query fails. That is the revision-1 contradiction, and it does not depend on row order. |
| R7a | **new** `tests/Integration.Tests/Automation/LegacyRuleRowApiIntegrationTests.cs` (same collection and reset) → `A_rule_stored_from_a_name_beginning_with_the_separator_is_listed_with_the_other_rules_of_its_fab`. Arrange: A (valid) and B (positional `("\|", "1")`), both Active in `munich`. Act: `aspire.CreateAdminClientAsync("automation")`, `GET /rules?fabId=munich`. Assert: 200. The array holds A's and B's names. B's `action.variableName` is `""` and `action.valueExpression` is `"\|1"`. | Status `InternalServerError`, not `OK` (the list query materialises B and throws). If a different non-200 status comes back, quote it verbatim; any non-200 is the red. |
| R7b | same file → `A_rule_stored_from_a_name_beginning_with_the_separator_can_be_archived`. Arrange: B as in R7a. Read B's current version **without materialising the row**: `context.Database.SqlQuery<int>($"SELECT version AS \"Value\" FROM rules WHERE rule_id = {B.Id.Value}")`, not `GET` (R7a's red) and not `context.Rules`. Act: `rules.SendAsync(RuleRequests.Conditional(B.Name.Value, "archive", version))`. Assert: 200. | Status `InternalServerError`, not `OK` (the archive handler's `GetByNameAsync` materialises B and throws). As above, any non-200 is the red; quote it. |

All three classes need shard entries. Append
`|FullyQualifiedName~SmartSentinelEye.Integration.Tests.Automation.RuleCacheSeederIsolationIntegrationTests.|FullyQualifiedName~SmartSentinelEye.Integration.Tests.Automation.LegacyRuleRowApiIntegrationTests.`
to `shard-4.filter`.

**Why R5 is not given a summary assertion.** R5 is committed and stays unedited. R6's assertion (4) pins the summary. **A summary
assertion would not have caught the adversary's other point anyway**: a per-rule `catch (Exception)` also produces "2 seeded, 1 left
out". That point is G5's job, below.

### The adversary's tests (`029569c8`), indexed

| ID | Test | At `029569c8` | After the fix |
|---|---|---|---|
| A1 | `RuleActionColumnSeparatorAdversarialTests.A_row_the_old_write_path_stored_loads_and_packs_back_to_the_same_text` (rows `\|`, `\|x`, ` \|x`, `\t\|x`, `a\|`+62×`b` with a 4096-character expression) | red, 5 rows: `FromColumn` throws `ArgumentException` (blank name; expression over 4096) | **green under revision 2's FR-003.** Both assertions hold: `FromStored` throws for no text, and `ToColumn` rejoins the two parts with the `\|` the split removed, so the packed text comes back byte for byte. **Its expectation is correct and it stays unedited.** Under revision 1's contract it could never go green. |
| A2 | `…AdversarialTests.Every_variable_name_From_accepts_reads_back_from_the_column_unchanged` | red: 3 accepted names hold `\|` | green: no name `From` accepts holds `\|`, and `FromStored` reconstructs the rest |
| A3 | `VariableNameGrammarExhaustiveParityTests` (every UTF-16 code unit in four positions; surrogates, combining marks, Jamo, compatibility characters, normalisation) | red: 65 485 disagreements, plus the surrogate and NFD rows | green, **only if** the copy follows `VariableName.IsValidIdentifier` code unit by code unit, without normalising and without iterating runes or graphemes |
| A4 | `RuleCacheSeederFailureTests` (a database outage is logged once at `Error` and the host keeps starting; cancellation propagates and is not logged) | green | green, and unmodified |

### Guards (green before and after)

| ID | Test | Pins |
|---|---|---|
| G1 | `RuleActionTests` → `SetVariableValue_accepts_a_letter_led_name_of_letters_digits_and_underscores` (Theory: `oeeLine1`, `x`, `line_1`, `Temperatur_Ofen_ä`, 64 × `a`) | The grammar is not stricter than SystemVariables' code. |
| G2 | `tests/Automation.Infrastructure.Tests/Persistence/Configurations/RuleActionColumnConverterTests.cs` → `A_stored_action_whose_variable_name_predates_the_grammar_still_loads`: `FromColumn("SetVariableValue\|line.state\|1")` has name `line.state`, expression `1` | FR-003. **Goes red if the read path calls `From`.** |
| G3 | same file → `A_value_expression_containing_the_separator_round_trips`: `From("lineAlarm", "$.payload.a > 1 \|\| $.payload.b > 1")` through `ToColumn`/`FromColumn` equals the original | The expression is the last segment, so `\|\|` survives. |
| G4 | same file → `A_row_written_from_a_name_containing_the_separator_decodes_as_it_always_has`: `FromColumn("SetVariableValue\|line\|1\|1")` has name `line`, expression `1\|1` | FR-005: legacy rows still load. US2 handles them, not the converter. |
| G5 | *(revision 2)* `RuleCacheSeederIsolationIntegrationTests` → `A_failure_other_than_a_parse_error_still_fails_the_seeding_as_a_whole`. Three **valid** Active rules A, B, C. The seeder gets a private `IRuleCache` decorator over `InMemoryRuleCache` that throws a planted `InvalidOperationException` when upserting B. Assert: exactly one `Error`; its message starts with `Rule cache seeding failed`; its exception is the planted instance; no `Error` contains B's identifier. | FR-006: the per-rule catch is typed. Green before (no per-rule catch) and after (`AelParseException` only). **Goes red if the catch is widened** to `Exception` or a base type: B would then be logged as left out. |
| G6 | *(revision 2)* **new** `tests/Automation.Application.Tests/Evaluation/CompiledRuleStoredNameTests.cs` → `A_rule_compiles_whatever_variable_name_its_stored_action_carries` (Theory over positional-constructor actions: `("", "true \|\| true")`, `(" ", "true \|\| true")`, `("line.state", "1")`). `CompiledRule.From(rule)` does not throw, and `compiled.Action` equals the rule's action. Build the rule as `CompiledRuleCharacterisationTests` does. | FR-009: compilation judges AEL only. Green before and after. **Goes red if a name check is added to compilation**, which would drop `line.state` rules and put `ArgumentException` into the seeder's catch. |

**Declared fixture change (T007).** `tests/Architecture.Tests/RuleActionBuildCharacterisationTests.cs:34,37` builds an action from
`variableName: "line.state"`, a name FR-001 makes invalid. Change the input and the expected value to `lineState`. The behaviour that test
pins (a `SetVariableValue` request builds a `SetVariableValue` carrying the given name and expression) is unchanged, and the test is green
before and after. `:82` stays: it refuses on the missing expression before `From` runs. It is declared here, at phase 3, so that it is not
an engineer editing a test to reach green.

**Added by the engineer (new member, new test, green).** `RuleActionTests` →
`SetVariableValue_FromStored_reconstructs_whatever_the_column_decodes_to` (Theory: `("line.state", "1")`, `("", "|1")`,
`(" ", "x|1")`, `("\t", "x|1")`, and `("a", 62 × "b" + "|" + a 4096-character expression)`). Each returns exactly the two strings it was
given. This way Domain's ≥ 90 % gate (ADR-0065) covers `FromStored` from its own test project. It cannot be written in 4a without a
compile error. The behaviour is already red-evidenced through the converter by A1.

### Runs

```sh
dotnet build -c Release
dotnet test tests/Automation.Domain.Tests
dotnet test tests/Automation.Application.Tests
dotnet test tests/Automation.Infrastructure.Tests
dotnet test tests/Architecture.Tests --filter "FullyQualifiedName~VariableNameGrammar|FullyQualifiedName~RuleVariableNameEndpoint|FullyQualifiedName~FromStored|FullyQualifiedName~RuleActionBuild|FullyQualifiedName~RuleCreateEndpoint|FullyQualifiedName~AutomationRegistration"
dotnet test tests/Integration.Tests --filter "FullyQualifiedName~RuleCacheSeederIntegrationTests|FullyQualifiedName~RuleCacheSeederIsolationIntegrationTests|FullyQualifiedName~LegacyRuleRowApiIntegrationTests|FullyQualifiedName~RuleReadIntegrationTests|FullyQualifiedName~RuleLifecycleIntegrationTests"   # needs Docker / the Aspire fixture
```

`VariableNameGrammar` matches both R2's class and A3's. The integration filter includes the two existing rule read and lifecycle classes,
to show they stay green beside R7a and R7b on the same fixture database.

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
- Dev stack (SC-004): set a second valid Active rule's `action_packed` to `'SetVariableValue|||1'` and restart `automation`. Expect one
  `Error` naming it, no `Rule cache seeding failed`, and a summary counting it as left out. Then `GET /rules?fabId=<its fab>` answers 200
  and shows it with `variableName: ""`, and archiving it with the `GET /rules/{name}` ETag answers 200.
- §IV: N/A, as above. State it in the PR's latency section with the leg named.

## Risks

- **The engineer wires the grammar into the read path.** G2 goes red, and the IL and source guards (R4) fail if `FromStored` is called
  anywhere else.
- **The engineer puts any content check back into `FromStored`.** A1 goes red: a blank check fails the blank-name rows, and a length check
  fails the 4096 row. R6, R7a and R7b go red with it.
- **A stored `SetVariableValue` no longer guarantees `From`'s invariants.** A future consumer that assumes a non-blank name or an
  expression of at most 4096 characters on a stored action would be wrong. Today's consumers were read, and none assumes either:
  `RuleMappings` (DTO), `CompiledRule` (parses), `RuleEvaluator` (copies the name), `DryRunRuleQueryHandler` (compiles in its try). The
  why-comment on `FromStored` is the warning.
- **A compiling blank-name row fires, and SystemVariables logs a refusal for every effect.** The log volume is one line per matching
  event, as for `line.state` today. Its audit message fails too and is dead-lettered (read from the code, not observed). Accepted: these are contrived development rows only, and the row is listed and archivable.
- **An unexpected exception in `Upsert` still aborts seeding for every later rule.** That is deliberate (FR-006, G5): it is a code
  defect, and it is logged once and loudly. If AEL ever gains a failure that is not an `AelParseException`, that change must route it
  through `AelParseException` or extend this catch with its reasons, not widen it.
- **The integration tests plant through the positional constructor.** That bypasses `From`, on purpose and in tests only (as A1 does),
  and it is the only way to write the old path's row after the fix.
- **The grammar copy drifts from SystemVariables.** R2 fails.
- **Seeder test ordering.** Postgres returns heap order without `ORDER BY`. R5's log assertion is order-independent, and its cache
  assertion holds after the fix in any order.
- **R5, R6 and G5 run against the shared fixture database.** `ResetAutomationAsync` deletes rules at the start, as every Automation
  integration class does, so R6's "2 Active rule(s)" counts only its own rules. The seeder under test is constructed in-process. The
  running `automation` service's own cache is never read or affected. R7a and R7b do call the running service, and its cache never
  holds B, because B is planted in the database and not published through the API.
- **Behaviour visible to callers.** Names that `POST /rules` accepted before, such as `line.state` and `line-1`, are now refused. None of
  them could ever be set by SystemVariables, and no seed, e2e spec or scenario in the repository uses one (searched).
