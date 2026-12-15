# Tasks 528: Two rules setting one variable from one event both apply, and the later one stays

**Spec**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Issue**: #3315 (feature-level; no per-task issues).

**Board**: the lane picked #3315 from Project #13 (Todo, `agent:ready`), and that pick presupposes the issue is on the board. This agent's
`gh` token lacks `read:project`, so it could not confirm the card. The orchestrator holds it (spec A2).

**Phase 4a colour: RED** (behaviour-changing: a second rule's value request on one event is now applied).
- R1 and R2 must each be observed failing on unchanged production code **by assertion**, not by a build error, and quoted verbatim in the
  PR. A red test that arrives green is a phase-4 failure: stop and report it, do not adjust it.
- K1-K4 cannot compile until their members exist. They are written in the working tree, their compile errors are quoted, and they are
  committed with their fix. They are never offered as red evidence.
- C2 is a characterisation test, green on arrival by nature and declared as such. Its counterfactual (M3) is run after green.

**Adversarial pass**: optional. If run, its seams are a nil `Rule` on the wire, the casing of `rule` in the JSON, and a mixed pair of one
request with a rule and one without for one event. **Security-sensitive**: no (spec, *Auth*). `/code-review` at phase 6.

**Roles**:
- **test-writer**: T002-T005.
- **backend-engineer** (one, on one branch): T006-T010. It receives T002, T003 and T005's verbatim output as its brief, and may edit no
  test beyond E1.
- **orchestrator**: T001 and T011.

**Forbidden in every task**:
- a `V2` of the contract, any ADR, the constitution, or CLAUDE.md;
- the sweep (`VariableValueRequestDedupSweepHostedService.cs`) and its tests;
- any `Log.cs`, AuditObservability, LayoutComposition, AppHost, Wolverine/outbox/listener settings, or shard filters;
- a sequence number or `ON CONFLICT … DO UPDATE` (spec, *Out of scope*);
- any existing assertion. The only existing-test edits allowed are E1-E3 (plan, *Declared edits*), and in revision 2, E4 and E5
  (plan, *Revision 2*);
- suppressions, thresholds, `.editorconfig` or analyzer changes, and `--no-verify`.

Legend: `[P]` = owns files disjoint from the other `[P]` tasks of its phase (ADR-0109). **Foundational**: T006 (the contract member)
blocks T007, T008 and K1-K4. After T006, the Automation task (T007) and the SystemVariables task (T008) own disjoint files. One engineer
writes both in sequence: the marker is file-disjointness, not a licence for two writers on one index.

## Phase 1: Baseline (orchestrator)

- [x] **T001** [US1] On the branch with a clean tree, run `dotnet test -c Release` for `tests/Shared.Contracts.Tests`,
      `tests/Automation.Application.Tests` and `tests/SystemVariables.Application.Tests`. Record the pass counts of
      `SystemVariableValueRequestedV1HandlerTests`, `ValueRequestRefusalOrderCharacterisationTests`, `RuleEvaluatorTests`,
      `RuleEvaluatorEffectOrderCharacterisationTests` and `SystemVariableValueRequestedV1Tests`. If anything is already red, stop and
      report it.

## Phase 2: Red first (test-writer; production code untouched)

- [x] **T002** [P] [US1] In `tests/SystemVariables.Application.Tests/EventHandlers/SystemVariableValueRequestedV1HandlerTests.cs`:
      - **E2**: add to `FakeDedupStore` a `ReservedByRule` set and a public
        `TryReserveAsync(FabIdentifier, string, Guid rule, Guid causingEventIdentifier, CancellationToken)` that adds to it. Leave the
        existing member and `Reserved` alone.
      - Add the private `FromWire(name, value, causing, rule, metadata)` helper (plan, *Tests*: Web options both ways).
      - Add **R1** `Two_rules_setting_one_variable_from_one_event_both_apply_and_the_second_value_stays` and **C2**
        `A_redelivery_of_one_rules_request_is_a_no_op_even_under_a_new_message_identifier`.

      In `ValueRequestRefusalOrderCharacterisationTests.cs`, apply **E3**: add the same public method to `RecordingDedupStore`.

      Run the project. Capture **verbatim**: R1 red on `ShouldBe(75)` with `50`, C2 green, and every other test green at T001's count.
      Depends on T001.
- [x] **T003** [P] [US1] In `tests/Integration.Tests/Automation/EventReachesItsEffectsTests.cs` (already on `shard-3.filter`; **no
      filter edit**):
      - Give `ActivateRuleAsync` the trailing `valueExpression` parameter, defaulting to today's literal.
      - Add the version-and-value poll helper.
      - Add **R2** `Two_rules_setting_one_variable_from_one_event_both_apply_and_the_later_declared_rule_wins` (plan, *Tests*).

      Take the lane stack lock and stop any running AppHost first. Run
      `dotnet test tests/Integration.Tests -c Release --filter "FullyQualifiedName~EventReachesItsEffectsTests"`. Capture **verbatim**: R2
      red on the version assertion (advanced by 1, last value `50`), and the four existing tests green. If the stack cannot boot, report
      that verbatim and stop; do not skip. Depends on T001.
- [x] **T004** [US1] Commit T002 and T003 as one commit: `test(system-variables): two rules setting one variable from one event both
      apply (red)` (ADR-0030). It must **build**, and it leaves R1 and R2 red until T008's commit. Depends on T002 and T003.
- [x] **T005** [US1] Write **K1-K4** in the working tree (plan, *Tests*) and **do not commit them**:
      - K1 in `tests/Shared.Contracts.Tests/SystemVariableValueRequestedV1Tests.cs`;
      - K2 in `RuleEvaluatorTests.cs`;
      - K3 in `FabEventIngestedV1HandlerTests.cs`;
      - K4 in `tests/Integration.Tests/SystemVariables/VariableValueRequestDedupStoreIntegrationTests.cs`, which is already on
        `shard-1.filter`.

      Build the three test projects and quote the compile errors verbatim: missing `Rule` member, missing constructor argument, missing
      store overload. Hand T002, T003 and T005's outputs to the engineer as its brief. Depends on T004.

## Phase 3: Fix (backend-engineer; may not edit T002-T005's tests, beyond E1)

- [x] **T006** [US1] **Foundational**. `src/Shared.Contracts/SystemVariables/SystemVariableValueRequestedV1.cs`:
      - add the trailing `Guid? Rule = null` and its short-why doc (plan §1);
      - in `SystemVariableValueRequestedV1Handler.cs:44`, add one discard so the deconstruction compiles, and nothing else.

      K1 green. Commit `feat(contracts): a value request names the rule that produced it`, with K1. Depends on T005.
- [x] **T007** [P] [US1] Automation (plan §2):
      - `RuleActionEffect.SetVariableValue` gains `Guid Rule`, and the `SwitchWallScene` doc sentence is corrected;
      - `RuleEvaluator.cs:60-62` passes `rule.Identifier.Value`;
      - `FabEventIngestedV1Handler.PublishVariableAsync` passes `Rule: setVariableValue.Rule`;
      - the header's `Metadata.EventIdentifier` paragraph (`:29-39`) is replaced by at most two lines;
      - apply **E1** (`RuleEvaluatorEffectOrderCharacterisationTests.cs:95,98`).

      K2 and K3 green, and every other Automation test unchanged and green. Commit `feat(automation): publish the firing rule on a value
      request`, with K2, K3 and E1. Depends on T006.
- [x] **T008** [P] [US1] SystemVariables (plan §3-4):
      - the second `IVariableValueRequestDedupStore` member;
      - the store's shared private reservation with `NoRule`, and the four-column `ON CONFLICT`;
      - the `RuleScopeVariableValueRequestDedup` migration, scaffolded with `dotnet ef` and with a hand-written body (Up and Down as plan
        §4);
      - in the handler, the six-field deconstruction and the `ReserveAsync` branch, with named `Guid` arguments;
      - the comments in the interface, store, handler and module (`:129-130`).

      R1 and K4 green, and C1, C3, C4 and C6 green and unmodified. Commit `fix(system-variables): dedup a value request per rule, so the
      later rule's value stays`, with K4. Depends on T006; independent of T007.
- [x] **T009** [US1] Run in Release:
      - the three unit projects, `tests/SystemVariables.Infrastructure.Tests` and `tests/Architecture.Tests`;
      - the integration filter
        `FullyQualifiedName~VariableValueRequestDedupStoreIntegrationTests|FullyQualifiedName~VariableValueRequestDedupSweepIntegrationTests|FullyQualifiedName~EventReachesItsEffectsTests`,
        under the stack lock.

      R1, R2 and K1-K4 must be green. C1-C7 must be green and unmodified: `git diff origin/develop -- tests` shows only the new tests,
      E1-E3 and R2's helper changes.

      Then run counterfactuals **M1-M4 and M6** (plan), quote each output, and revert each. M5 is optional. M1 and M6 need the stack.
      Depends on T007 and T008.
- [x] **T010** [US1] Stop the Aspire stack first, or MSB3027 masquerades as a broken build. Then:
      - run `dotnet build -c Release`, and `dotnet format --verify-no-changes` on every touched project. Both must be clean.
      - check that each commit builds on its own: check out T004, T006, T007 and T008's commits in turn and `dotnet build -c Release`.
      - check that the T008 commit builds without T007's: rebase it onto T006 in a scratch branch, build, and discard the scratch branch.

      Never use `--no-verify`. Depends on T009.

## Phase 4: Verify (orchestrator)

- [x] **T011** [US1] *(stack half done; CI shard-1/shard-3: run `49448930386`, jobs `152223839909` and `152223839962`, both passing)* Phase 5 per plan, *Verification*, steps 1-7, into
      `specs/528-the-later-rule-sets-the-variable/verification.md`:
      - the value, `75` at `v0 + 2`;
      - the two dedup rows naming both rules and one event;
      - the **`xmin` comparison** that answers #3315's *Notes*;
      - the §IV line;
      - CI run ids for shard-1 and shard-3.

      **If the two `xmin` differ**: record both values, file a separate **unlabelled** bug issue citing them and spec 528's *Is the
      reservation atomic*, and do not widen this PR. Depends on T010 and the PR.
      *(Revision 2: the stack half ran, and the `xmin` criterion turned out to be confounded by EF Core's savepoint. The corrected
      criterion is plan, *Verification*, step 5: one `%v` and one `COMMIT` per request, which `verification.md` observed. No issue is
      filed. Only the CI run ids remain, and they come after the PR.)*

## Phase 5: Revision 2 (phase-6 findings; plan, *Revision 2*)

**Colour: characterisation, observed green.** No behaviour changes.
- A red test other than a declared counterfactual is a regression: stop and report it.
- An existing assertion that would need editing means behaviour moved: block.
- E4 adds one assertion and edits none. E5 edits two comments. K5 is a new test.
- None of the three can be observed red first, because each pins behaviour that is already correct. Each is shown able to fail by
  its counterfactual instead.

**Roles**:
- **orchestrator**: T012 and T020 (T-PR), and T011's CI ids.
- **test-writer**: T013-T015.
- **backend-engineer** (one, on this branch): T016-T018. It receives T013 and T014's verbatim output as its brief, and may edit no
  test.
- **backend-reviewer**: T019, the phase-6 delta review.

**Forbidden in revision 2**, in addition to the list at the top:
- any Wolverine setting: a failure policy, `UseSyncRetryBlock`, or a sending mode. #3438 and #3439 own those.
- any ADR, including the stale citation in `0185-…md:167`, and the constitution.
- renaming the store overloads (N8 is accepted).
- any assertion edit other than E4's addition.
- spec, task or issue numbers in a code comment.

**Lane SDK**: `~/.dotnet` (10.0.405). The SDKs under `/usr/local/share/dotnet` do not satisfy `global.json` (10.0.401,
`latestPatch`).

- [x] **T012** [US1] (orchestrator) Baseline at `37c561ed`, with a clean tree:
      - `dotnet build -c Release` with T010's command. Record the warning count (expected **71**).
      - Run the five unit projects. Expected: 127 / 154 / 75 / 629 / 3316 (plan, *Gate*).
      - Quote `git diff --stat f05bb8bb 37c561ed -- src tests`, which must be empty. That makes T009's integration run the *before*
        for N3.

      If anything differs, stop and report it.
- [x] **T013** [P] [US1] (test-writer; unit only, no stack lock) In
      `tests/SystemVariables.Application.Tests/EventHandlers/SystemVariableValueRequestedV1HandlerTests.cs`:
      1. **MR1-gap**: apply the handler swap (plan, *N4*) and run R1. Quote it **green**. Revert, and quote
         `git diff --exit-code -- src`.
      2. **E4**: add the tuple assertion to R1. `Count.ShouldBe(2)` stays as it is.
      3. **E5**: make the two comment edits (plan, *N10*).
      4. Run the project. Quote **154/154** green.
      5. **MR1**: apply the swap again. Quote R1 red on the tuple assertion, with `Failed: 1, Passed: 153, Total: 154`. Revert, and
         quote `git diff --exit-code -- src`.

      Depends on T012.
- [x] **T014** [P] [US1] (test-writer; **stack lock**) Add **K5** to
      `tests/Integration.Tests/SystemVariables/VariableValueRequestDedupStoreIntegrationTests.cs` (plan, *N4*). The class is already on
      `shard-1.filter`, so do not edit the filter.
      - Take the lane stack lock and stop any running AppHost.
      - **Run A**: `dotnet test tests/Integration.Tests -c Release --filter "FullyQualifiedName~VariableValueRequestDedupStoreIntegrationTests"`.
        Quote **7/7** green.
      - **Run B**: apply **MK5** in the store's parameter array and run the same filter. Quote K5 red and the other six green
        (`Failed: 1, Passed: 6, Total: 7`).
      - Revert MK5, quote `git diff --exit-code -- src`, and release the lock.

      Hold the lock across both runs. If the stack cannot boot, report it verbatim and stop; do not skip the run. Depends on T012.
      T013 and T014 own different test projects.
- [x] **T015** [US1] (test-writer) Commit T013 and T014 together: `test(system-variables): pin which column the rule and the causing
      event land in`. It must build, with 71 warnings. Depends on T013 and T014.
- [x] **T016** [US1] (backend-engineer) **N3 and N9** in `src/SystemVariables/Infrastructure/Persistence/VariableValueRequestDedupStore.cs`
      only (plan, *N3 and N9*):
      - fold the private `ReserveAsync` into the public rule member;
      - the no-rule member calls it with `rule: NoRule, causingEventIdentifier: causingEventIdentifier`;
      - one parameter per line in both signatures.

      Run `SystemVariables.Infrastructure.Tests` and `Architecture.Tests` (75 / 3316). Build with T010's command: **70** warnings, and
      no S107 left in this file. Commit `refactor(system-variables): fold the dedup store's reservation into its rule member`. T018
      runs the integration net. Depends on T015.
- [x] **T017** [P] [US1] (backend-engineer) **N1, P2 and N2** (plan, *N1, P2 and N2*):
      - the comment edits in `FabEventIngestedV1Handler.cs`, `SystemVariableValueRequestedV1Handler.cs` and
        `IVariableValueRequestDedupStore.cs`;
      - the twelve citations in `docs/domain/{README,automation,event-ingestion,layout-composition,system-variables}.md`.

      Take each number from the final file with the plan's `grep`, and confirm that `SystemVariableValueRequestedV1Handler.cs:40` is
      still `Handle`. Build: 70 warnings. Commit `docs: the dedup comments name the rule and drop the outbox, and the domain docs cite
      the moved lines`. These files are disjoint from T016's, and the same engineer writes both, in sequence. Depends on T015.
- [x] **T018** [US1] (backend-engineer) The gate (plan, *Gate*). Stop any AppHost first, or MSB3027 masquerades as a broken build.
      - `dotnet build -c Release` gives 70 warnings, and `dotnet format --verify-no-changes` passes on every touched project.
      - **Per-commit build**: check out T015's, T016's and T017's commits in turn. Expect 71, 70 and 70 warnings, and no new
        warning beyond 71 anywhere.
      - The five unit projects pass at T012's counts.
      - **Run C**, under the **stack lock**:
        `FullyQualifiedName~VariableValueRequestDedupStoreIntegrationTests|FullyQualifiedName~EventReachesItsEffectsTests.Two_rules_setting_one_variable_from_one_event_both_apply_and_the_later_declared_rule_wins`.
        Expect **8/8**: K4 ×3 and C3 ×3, unmodified since `37c561ed`, plus K5 and R2.
      - `git diff 37c561ed -- tests` shows only E4, E5 and K5.

      Never use `--no-verify`. Depends on T016 and T017.
- [x] **T019** [US1] (backend-reviewer) **Phase-6 delta review** of `git diff 37c561ed..HEAD -- src tests docs/domain` only. Check that:
      - N3 preserves behaviour: the guards, the SQL, the parameter order and the named `Guid`s;
      - E4 and K5 assert what they claim, and the counterfactual outputs match the plan;
      - each comment is a short why, with no spec, task or issue number;
      - the twelve citations resolve, and the three `:40` citations still hold;
      - no Wolverine setting changed;
      - the build has 70 warnings.

      Every finding is resolved or accepted in writing before T020. Depends on T018.
- [ ] **T020** (T-PR) [US1] (orchestrator) Record in the PR body:
      - **N5**: quote M1 and M6 **separately**, from `_lane/green_3315.txt`.
        - **M1**: two K4 tests went red, `Two_rules_reserve_the_same_variable_and_causing_event_independently` **and**
          `A_request_naming_a_rule_and_one_naming_none_reserve_independently`, with `Failed: 2, Passed: 4, Total: 6`. The plan
          predicted only the first. The second went red because `NoRule` collides with the no-rule key. The Shouldly values were
          filtered out of the capture, and only `should be` / `but was` remain. Say so, and do not reconstruct them.
        - **M6**: R2 red with `value should be "75" but was "50"`, `Last observed: version 2, value 50`.
      - **N6**: declare that `FakeDedupStore` and `RecordingDedupStore` changed from `private` to `internal` in T002. Both are nested
        test types, so the change is harmless. Give the T002 reason if its output records one; otherwise say that none was recorded.
      - **CR-1**: accepted, citing spec *Deploy*, "Producer re-run across the deploy". **CR-2**: accepted, citing spec *Deploy*,
        "Schema and binary change together". **N8**: accepted, because a rename would force K4 edits.
      - **Follow-ups**: I1 is #3439, I2 is #3438 and P1 is #3440. P3 is `verification.md` step 5.
      - **Revision-2 evidence**:
        - the colour (characterisation);
        - MR1-gap green, then MR1 red; K5 green, then MK5 red;
        - N3's before (T009, with the empty diff) and after (T018);
        - warnings 71 → 70.
      - **The brief's correction**: a store-side swap is caught by K5, not R1.

      Then complete T011 with the CI run ids.

## Dependencies

```
T001 ─┬─ T002 ─┐
      └─ T003 ─┴─ T004 ── T005 ── T006 ─┬─ T007 ─┬─ T009 ── T010 ── (PR) ── T011
                                         └─ T008 ─┘
```

- T002 and T003 can run in parallel: different test projects.
- T007 and T008 own disjoint contexts and both build on T006 alone. They are written in sequence by one engineer.
- T006 is the foundational block. Nothing after it fans out beyond the T007/T008 pair.

**Revision 2**:

```
T012 ─┬─ T013 ─┐
      └─ T014 ─┴─ T015 ─┬─ T016 ─┬─ T018 ── T019 ── T020 (PR) ── T011 (CI ids)
                         └─ T017 ─┘
```

- T013 (unit) and T014 (integration, under the stack lock) own different test projects.
- T016 (the store) and T017 (comments and docs) own disjoint files. One engineer writes them in sequence.
- **Stack-lock runs**: A and B in T014, held across both, and C in T018. Nothing else in revision 2 needs the stack.

## Noted, not in this issue

- **R-replay / R-scale** (spec): a sequence number would be a design decision. Nothing asks for one while ADR-0124 and ADR-0153 hold.
- **Spec 296 T122's unrecorded observation**: T011 step 5 records it for SystemVariables. The wall-switch store has the same shape and is
  not re-observed here.
- **The dedup-hit line does not name the rule**: its text is characterised, so naming the rule would be its own change.
- **R-send** (#3439), **pinning the failure policy** (#3438) and **the `CreatedAt` tie** (#3440) are already filed, and are not
  re-filed.
- **`docs/adr/0185-…md:167`** cites `FabEventIngestedV1Handler.cs:163, 179, 195`. It was stale before this branch, and the lane writes
  no ADR.
