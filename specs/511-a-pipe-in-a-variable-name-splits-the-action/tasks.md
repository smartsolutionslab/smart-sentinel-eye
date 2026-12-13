# Tasks: A rule's variable name cannot split its stored action

**Spec**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Issue**: #3312. No per-task issues. **Board**: the orchestrator's pick
(ADR-0144 step 0) found it on Project #13. From this session, `gh issue view 3312 --json projectItems` returned `[]` (probably token scope:
`read:project`). Confirm the card before the phase-3 gate is claimed.

**Engineer**: backend (Automation only). **No** contract, AppHost, migration, frontend, Helm or other-context production change.

**Phase 4a colour: red (behaviour-changing).** R1–R7 and A1–A3 must be observed failing on the unfixed code, and the output quoted
verbatim in the PR. An R-test that arrives green is a phase-4 failure: stop and report, do not adjust it. G1–G6, A4 and T007 are guards
expected **green** before and after, and the engineer must leave them unmodified.

**Revision 2 (2026-12-10).** The adversarial pass (`029569c8`, A1–A4 in plan §Tests) showed that revision 1's `FromStored` could not
satisfy FR-003. T015–T019 are the second red pass that revision 2 adds. T010 and T012 change their briefs, and now depend on T019. IDs are
kept stable for resumption, so they are not in numeric order.

**Never touched by the engineer**: every test file in T002–T008 and T015–T017; the adversary's `RuleActionColumnSeparatorAdversarialTests.cs`,
`VariableNameGrammarExhaustiveParityTests.cs` and `RuleCacheSeederFailureTests.cs`; `RuleCreateEndpointCharacterisationTests.cs`,
`AutomationRegistrationCharacterisationTests.cs`, `AutomationModelCharacterisationTests.cs` and `CompiledRuleCharacterisationTests.cs`. The
one pre-existing assertion that changes (T007) is declared here and done by the test-writer.

**§IV**: leg *Event → overlay state*. Rules evaluate on it, but this change does not touch evaluation or lookup. N/A for measurement.

Format: `[ID] [P?] [Story] Description`. `[P]` means the task owns files no other open task touches (ADR-0109).

## Phase 1: Baseline

- [x] **T001** [US1/US2] On the branch with a clean tree, run `dotnet build -c Release`, then `Automation.Domain.Tests`,
      `Automation.Infrastructure.Tests`, and `Architecture.Tests` filtered as in plan §Runs. Record the pass counts. If anything is already
      red, stop and report it.

## Phase 2: Red first (test-writer)

All of T002–T008 own disjoint files and can run in parallel. Each must compile against `5a8ce77e`, with no reference to
`SetVariableValue.FromStored` as a C# symbol.

- [x] **T002** [P] [US1] `tests/Automation.Domain.Tests/Rule/RuleActionTests.cs`: add **R1**
      `SetVariableValue_refuses_a_variable_name_SystemVariables_would_refuse` (Theory, rows and exact message in plan R1) and **G1**
      `SetVariableValue_accepts_a_letter_led_name_of_letters_digits_and_underscores`. Depends on T001.
- [x] **T003** [P] [US1] **New** `tests/Architecture.Tests/VariableNameGrammarParityTests.cs`: **R2**
      `Automation_accepts_a_variable_name_exactly_when_SystemVariables_does` (Theory over the R1 and G1 rows plus a 65-character name).
      Depends on T001.
- [x] **T004** [P] [US1] **New** `tests/Architecture.Tests/RuleVariableNameEndpointTests.cs` over `AutomationEndpointHost`: **R3**
      `Create_refuses_a_variable_name_containing_the_action_separator_and_stores_nothing`. Mirror the private `Body`/`CreateAsync`/`Caller`
      helpers of `RuleCreateEndpointCharacterisationTests` rather than editing that file. Depends on T001.
- [x] **T005** [P] [US1] `tests/Automation.Infrastructure.Tests/Persistence/Configurations/RuleActionColumnConverterTests.cs`: append
      **G2** `A_stored_action_whose_variable_name_predates_the_grammar_still_loads`, **G3**
      `A_value_expression_containing_the_separator_round_trips`, and **G4**
      `A_row_written_from_a_name_containing_the_separator_decodes_as_it_always_has`. Existing tests unchanged. Depends on T001.
- [x] **T006** [P] [US1] `tests/Architecture.Tests/FromStoredCallSiteTests.cs` and `FromStoredCallerIlTests.cs`: **R4a** and **R4b** as in
      the plan (regex, allowed paths, declaration path, `(Type, string)` targets, expected lists gain `RuleConfiguration.cs` /
      `RuleActionColumnConverter`, "two" dropped from the test names). The probe tests and
      `A_reference_from_a_command_handler_is_a_violation` must stay green. Depends on T001.
- [x] **T007** [P] [US1] `tests/Architecture.Tests/RuleActionBuildCharacterisationTests.cs:34,37`: `"line.state"` → `"lineState"`, in the
      input and the expected value. `:82` is left alone. This is green before and after, and declared in plan §Tests. Depends on T001.
- [x] **T008** [P] [US2] **New** `tests/Integration.Tests/Automation/RuleCacheSeederIntegrationTests.cs`: **R5**
      `A_rule_whose_stored_action_does_not_compile_is_left_out_and_every_other_active_rule_is_seeded`, with a private hand-written
      `IDbContextFactory<AutomationDbContext>` and a private capturing logger (the pattern of
      `MediaMtxSourceRepairLogVolumeIntegrationTests`). Append its class clause to `tests/Integration.Tests/ci-shards/shard-4.filter`.
      Depends on T001.
- [x] **T009** [US1/US2] Run everything in plan §Runs. Capture **verbatim**: R1–R5 red for the reasons in plan §Tests; G1–G4, T007, and
      every pre-existing test green. If R5 cannot run locally (no Docker), say so verbatim. The red then comes from CI on the test-only
      commit. Commit the tests as `test(automation): …`. The commit must build. Depends on T002–T008.

**Delivered**: T002–T008 in `b79b20bf`; T009's red is in the lane's `red_3312.txt`, where R5 was observed red by the adversary on the
stack. The adversary's A1–A4 are in `029569c8`. Those boxes are left for the orchestrator to tick against that evidence.

## Phase 2b: Red first, second pass (test-writer; revision 2)

All of T015–T018 own disjoint files and can run in parallel. Each must compile against `029569c8`, with no reference to
`SetVariableValue.FromStored` as a C# symbol. Plant the legacy row with the positional constructor `new RuleAction.SetVariableValue("|", "1")`
(plan §Tests, "Red, added in revision 2").

- [x] **T015** [P] [US2] **New** `tests/Integration.Tests/Automation/RuleCacheSeederIsolationIntegrationTests.cs`: **R6**
      `A_rule_stored_from_a_name_beginning_with_the_separator_is_left_out_by_identifier_and_every_other_active_rule_is_seeded_and_counted`
      (four assertions in the plan's order; the logger records exceptions; the first assertion's custom message lists every `Error` with
      its exception message), and **G5** `A_failure_other_than_a_parse_error_still_fails_the_seeding_as_a_whole` (a private `IRuleCache`
      decorator throws a planted `InvalidOperationException` for B). Private factory, logger and decorator; R5's file is not edited.
      Depends on T009.
- [x] **T016** [P] [US2] **New** `tests/Integration.Tests/Automation/LegacyRuleRowApiIntegrationTests.cs`: **R7a**
      `A_rule_stored_from_a_name_beginning_with_the_separator_is_listed_with_the_other_rules_of_its_fab` and **R7b**
      `A_rule_stored_from_a_name_beginning_with_the_separator_can_be_archived`. Use the admin client for `automation` and `RuleRequests`. R7b
      reads the version with `Database.SqlQuery<int>` on `rules.version`, never through `GET` or `context.Rules`. Depends on T009.
- [x] **T017** [P] [US2] **New** `tests/Automation.Application.Tests/Evaluation/CompiledRuleStoredNameTests.cs`: **G6**
      `A_rule_compiles_whatever_variable_name_its_stored_action_carries`. Depends on T009.
- [x] **T018** [P] [US2] `tests/Integration.Tests/ci-shards/shard-4.filter`: append the clauses for `RuleCacheSeederIsolationIntegrationTests`
      and `LegacyRuleRowApiIntegrationTests` (plan §Tests). Depends on T009.
- [x] **T019** [US1/US2] Run everything in plan §Runs and capture it **verbatim**. Expected: R6, R7a and R7b red for the plan's reasons,
      and A1–A3 still red as in `red_3312.txt`; G5, G6, A4 and every pre-existing test green. R6, R7 and G5 need the stack. If it cannot
      boot (the lock is held, or there is no Docker), say so verbatim; the red then comes from CI on the test-only commit. Commit as
      `test(automation): …`. The commit must build. Depends on T015–T018.

## Phase 3: Fix (backend-engineer; receives T009's and T019's output as its brief; may not edit, skip or relax any test above)

**T010 and T011 are one commit.** `From` gaining the grammar while the converter still calls `From` would make legacy rows unloadable at
that commit (G2 red), and rebase-merge lands commits individually (ADR-0087).

- [x] **T010** [US1] `src/Automation/Domain/Rule/RuleAction.cs`: `SetVariableValue.From` adds the grammar
      (`Ensure.That(...).Satisfies(...)`, with the message and check order in plan §Domain). The copy must follow
      `VariableName.IsValidIdentifier` code unit by code unit (A3). Add `SetVariableValue.FromStored`, **revised in revision 2**: only
      `Ensure.That(…).IsNotNull()` on each argument, no blank, length or grammar check, and no "stored invariants" helper shared with
      `From`. Add the new-member test `SetVariableValue_FromStored_reconstructs_whatever_the_column_decodes_to` (rows in plan §Tests) to
      `RuleActionTests`. Depends on T019.
- [x] **T011** [US1] `src/Automation/Infrastructure/Persistence/Configurations/RuleConfiguration.cs:223`: `ParseSetVariableValue` calls
      `FromStored`. No other change to the converter or the format. Commit with T010 as `fix(automation): …`. Depends on T010.
- [x] **T012** [P] [US2] `src/Automation/Infrastructure/Cache/RuleCacheSeederHostedService.cs` and `src/Automation/Infrastructure/Log.cs`:
      per-rule `catch (AelParseException)` with `LeftUncompilableRuleOutOfCache` at `Error`, and `SeededRuleCache(seeded, leftOut)` (plan
      §Infrastructure). **The catch names `AelParseException` and nothing else.** There is no `when` filter and no base type, because G5
      goes red otherwise. The outer catch-all is unchanged, and so is the DI registration. Own commit, `fix(automation): …`. Disjoint from
      T010/T011, so it can run alongside them. R6 needs T010/T011 as well as T012 to go green, so check it at T013, not per commit. Depends
      on T019.
- [x] **T013** [US1/US2] `dotnet build -c Release` clean (IDE0007, IDE0005, IDE1006, S-rules); `dotnet format --verify-no-changes` on the
      touched projects. R1–R7 and A1–A3 green; G1–G6, A4, T007 and every pre-existing test green and unmodified; Domain coverage
      ≥ 90 %. **Each commit builds on its own.** Never `--no-verify`. Depends on T011, T012.

## Phase 4: Verify (phase 5)

- [ ] **T014** [US1/US2] `/verify` on the dev stack, as in plan §Verification: SC-002 (400 with the FR-001 detail; `oeeLine1` → 201),
      then SC-003 (planted row → one `Error` with its identifier after an `automation` restart; another rule still fires; archive clears
      it), then SC-004 (a planted `SetVariableValue|||1` row → one `Error` with its identifier and no `Rule cache seeding failed`;
      `GET /rules` for its fab 200 and listing it; archive 200). Record in the PR the latency section *Event → overlay state: not touched*.
      Depends on T013 and the PR.

## Dependencies

```
T001 → { T002, T003, T004, T005, T006, T007, T008 } (parallel) → T009 → [adversary, 029569c8]
     → { T015, T016, T017, T018 } (parallel) → T019 → { (T010 → T011), T012 } (parallel) → T013 → T014
```

**Foundational work: none.** No Shared.Kernel, Shared.Contracts, AppHost or Aspire-resource task, so nothing blocks the fan-out above.
Single backend engineer. The parallelism is within phases 2 and 2b (test files) and between T010/T011 and T012 (Domain/converter vs.
seeder). T018 owns `shard-4.filter` alone, so T015 and T016 stay disjoint.

## Follow-ups to file (not this PR)

1. Publish commits Active before compiling (`PublishRuleCommandHandler.cs:39-45`).
2. SystemVariables' `VariableName` doc comment and FR-001 (ASCII) disagree with its code (Unicode) and with
   `apps/shared/src/api/systemVariables.schema.ts`.
3. The rule dialog has no client-side variable-name grammar (`apps/shared/src/api/rules.schema.ts:31`).
4. A blank-name effect fails its audit message and is dead-lettered (spec, "Corrected at review").
