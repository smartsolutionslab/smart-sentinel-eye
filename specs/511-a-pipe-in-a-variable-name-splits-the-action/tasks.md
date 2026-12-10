# Tasks: A rule's variable name cannot split its stored action

**Spec**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Issue**: #3312. No per-task issues. **Board**: the orchestrator's pick
(ADR-0144 step 0) found it on Project #13. From this session, `gh issue view 3312 --json projectItems` returned `[]` (probably token scope:
`read:project`). Confirm the card before the phase-3 gate is claimed.

**Engineer**: backend (Automation only). **No** contract, AppHost, migration, frontend, Helm or other-context production change.

**Phase 4a colour: red (behaviour-changing).** R1–R5 must be observed failing on the unfixed code, and the output quoted verbatim in the
PR. An R-test that arrives green is a phase-4 failure: stop and report, do not adjust it. G1–G4 and T007 are guards expected **green**
before and after, and the engineer must leave them unmodified.

**Never touched by the engineer**: every test file in T002–T008, `RuleCreateEndpointCharacterisationTests.cs`,
`AutomationRegistrationCharacterisationTests.cs`, `AutomationModelCharacterisationTests.cs`. The one pre-existing assertion that changes
(T007) is declared here and done by the test-writer.

**§IV**: leg *Event → overlay state*. Rules evaluate on it, but this change does not touch evaluation or lookup. N/A for measurement.

Format: `[ID] [P?] [Story] Description`. `[P]` means the task owns files no other open task touches (ADR-0109).

## Phase 1: Baseline

- [ ] **T001** [US1/US2] On the branch with a clean tree, run `dotnet build -c Release`, then `Automation.Domain.Tests`,
      `Automation.Infrastructure.Tests`, and `Architecture.Tests` filtered as in plan §Runs. Record the pass counts. If anything is already
      red, stop and report it.

## Phase 2: Red first (test-writer)

All of T002–T008 own disjoint files and can run in parallel. Each must compile against `5a8ce77e`, with no reference to
`SetVariableValue.FromStored` as a C# symbol.

- [ ] **T002** [P] [US1] `tests/Automation.Domain.Tests/Rule/RuleActionTests.cs`: add **R1**
      `SetVariableValue_refuses_a_variable_name_SystemVariables_would_refuse` (Theory, rows and exact message in plan R1) and **G1**
      `SetVariableValue_accepts_a_letter_led_name_of_letters_digits_and_underscores`. Depends on T001.
- [ ] **T003** [P] [US1] **New** `tests/Architecture.Tests/VariableNameGrammarParityTests.cs`: **R2**
      `Automation_accepts_a_variable_name_exactly_when_SystemVariables_does` (Theory over the R1 and G1 rows plus a 65-character name).
      Depends on T001.
- [ ] **T004** [P] [US1] **New** `tests/Architecture.Tests/RuleVariableNameEndpointTests.cs` over `AutomationEndpointHost`: **R3**
      `Create_refuses_a_variable_name_containing_the_action_separator_and_stores_nothing`. Mirror the private `Body`/`CreateAsync`/`Caller`
      helpers of `RuleCreateEndpointCharacterisationTests` rather than editing that file. Depends on T001.
- [ ] **T005** [P] [US1] `tests/Automation.Infrastructure.Tests/Persistence/Configurations/RuleActionColumnConverterTests.cs`: append
      **G2** `A_stored_action_whose_variable_name_predates_the_grammar_still_loads`, **G3**
      `A_value_expression_containing_the_separator_round_trips`, and **G4**
      `A_row_written_from_a_name_containing_the_separator_decodes_as_it_always_has`. Existing tests unchanged. Depends on T001.
- [ ] **T006** [P] [US1] `tests/Architecture.Tests/FromStoredCallSiteTests.cs` and `FromStoredCallerIlTests.cs`: **R4a** and **R4b** as in
      the plan (regex, allowed paths, declaration path, `(Type, string)` targets, expected lists gain `RuleConfiguration.cs` /
      `RuleActionColumnConverter`, "two" dropped from the test names). The probe tests and
      `A_reference_from_a_command_handler_is_a_violation` must stay green. Depends on T001.
- [ ] **T007** [P] [US1] `tests/Architecture.Tests/RuleActionBuildCharacterisationTests.cs:34,37`: `"line.state"` → `"lineState"`, in the
      input and the expected value. `:82` is left alone. This is green before and after, and declared in plan §Tests. Depends on T001.
- [ ] **T008** [P] [US2] **New** `tests/Integration.Tests/Automation/RuleCacheSeederIntegrationTests.cs`: **R5**
      `A_rule_whose_stored_action_does_not_compile_is_left_out_and_every_other_active_rule_is_seeded`, with a private hand-written
      `IDbContextFactory<AutomationDbContext>` and a private capturing logger (the pattern of
      `MediaMtxSourceRepairLogVolumeIntegrationTests`). Append its class clause to `tests/Integration.Tests/ci-shards/shard-4.filter`.
      Depends on T001.
- [ ] **T009** [US1/US2] Run everything in plan §Runs. Capture **verbatim**: R1–R5 red for the reasons in plan §Tests; G1–G4, T007, and
      every pre-existing test green. If R5 cannot run locally (no Docker), say so verbatim. The red then comes from CI on the test-only
      commit. Commit the tests as `test(automation): …`. The commit must build. Depends on T002–T008.

## Phase 3: Fix (backend-engineer; receives T009's output as its brief; may not edit, skip or relax any test above)

**T010 and T011 are one commit.** `From` gaining the grammar while the converter still calls `From` would make legacy rows unloadable at
that commit (G2 red), and rebase-merge lands commits individually (ADR-0087).

- [ ] **T010** [US1] `src/Automation/Domain/Rule/RuleAction.cs`: `SetVariableValue.From` adds the grammar
      (`Ensure.That(...).Satisfies(...)`, with the message and check order in plan §Domain); add `SetVariableValue.FromStored`, which applies
      today's invariants only. Add the new-member test `SetVariableValue_FromStored_reads_back_a_name_the_grammar_refuses` to
      `RuleActionTests`. Depends on T009.
- [ ] **T011** [US1] `src/Automation/Infrastructure/Persistence/Configurations/RuleConfiguration.cs:223`: `ParseSetVariableValue` calls
      `FromStored`. No other change to the converter or the format. Commit with T010 as `fix(automation): …`. Depends on T010.
- [ ] **T012** [P] [US2] `src/Automation/Infrastructure/Cache/RuleCacheSeederHostedService.cs` and `src/Automation/Infrastructure/Log.cs`:
      per-rule `catch (AelParseException)` with `LeftUncompilableRuleOutOfCache` at `Error`, and `SeededRuleCache(seeded, leftOut)` (plan
      §Infrastructure). The outer catch-all is unchanged, and so is the DI registration. Own commit, `fix(automation): …`. Disjoint from
      T010/T011, so it can run alongside them. Depends on T009.
- [ ] **T013** [US1/US2] `dotnet build -c Release` clean (IDE0007, IDE0005, IDE1006, S-rules); `dotnet format --verify-no-changes` on the
      touched projects. R1–R5 green; G1–G4, T007 and every pre-existing test green and unmodified; Domain coverage ≥ 90 %. **Each commit
      builds on its own.** Never `--no-verify`. Depends on T011, T012.

## Phase 4: Verify (phase 5)

- [ ] **T014** [US1/US2] `/verify` on the dev stack, as in plan §Verification: SC-002 (400 with the FR-001 detail; `oeeLine1` → 201),
      then SC-003 (planted row → one `Error` with its identifier after an `automation` restart; another rule still fires; archive clears
      it). Record in the PR the latency section *Event → overlay state: not touched*. Depends on T013 and the PR.

## Dependencies

```
T001 → { T002, T003, T004, T005, T006, T007, T008 } (parallel) → T009 → { (T010 → T011), T012 } (parallel) → T013 → T014
```

**Foundational work: none.** No Shared.Kernel, Shared.Contracts, AppHost or Aspire-resource task, so nothing blocks the fan-out above.
Single backend engineer. The parallelism is within phase 2 (test files) and between T010/T011 and T012 (Domain/converter vs. seeder).

## Follow-ups to file (not this PR)

1. Publish commits Active before compiling (`PublishRuleCommandHandler.cs:39-45`).
2. SystemVariables' `VariableName` doc comment and FR-001 (ASCII) disagree with its code (Unicode) and with
   `apps/shared/src/api/systemVariables.schema.ts`.
3. The rule dialog has no client-side variable-name grammar (`apps/shared/src/api/rules.schema.ts:31`).
