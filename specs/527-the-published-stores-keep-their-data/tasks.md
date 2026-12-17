# Tasks: The published stores keep their data

**Spec**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Issue**: #3328. No per-task issues.

**Status: Q1 answered 2026-12-17: K-A.** T006 applies. *Before the answer:* no task here started until the owner answered.
- **K-A** (recommended): T001-T011 apply as written.
- **K-C**: apply T001-T011 without T006, and redraft Keycloak as its own spec once its ADR exists.
- **K-B**: see §If Q1 = K-B.

**Board**: the lane picked #3328 from Project #13 (Todo, `agent:ready`). The orchestrator holds the card, so this phase adds nothing to
the board. The gate was not re-verified from here: the token lacks `read:project`.

**Roles**:
- **orchestrator**: T001, T008, T009, T010, T011.
- **test-writer**: T002-T004. It returns the verbatim red output.
- **infra-engineer**: T005-T007. It receives T004's verbatim output as its brief, and **edits no test and no snapshot**.

**Scope** (no other file changes): `src/AppHost/PublishLanePersistence.cs` (new), `src/AppHost/AppHost.cs`,
`tests/Integration.Tests/AppHostStackPersistenceTests.cs` (added members only),
`tests/Integration.Tests/AppHostComposition/Publish.snapshot.txt` (two inserted lines), and
`specs/527-the-published-stores-keep-their-data/**`.

**Phase 4a colours**:
- **US1 is red (behaviour-changing).** R1 (both cases) and S1 must be observed failing **by assertion** on the unfixed tree, and quoted
  verbatim in the PR. A red test that arrives green is a phase-4 failure: stop and report it, do not adjust it.
- **R2** is a guard: green before and after.
- **US2 is characterisation.** The five snapshot lanes and the eight existing persistence facts pass unmodified.

**§IV**: no leg.

**Format**: `[ID] [P?] [Story] Description`.
- Nothing is foundational in the Shared.Kernel or Contracts sense. Every task touches the AppHost or its tests, so there is no fan-out
  beyond T002 and T003.
- T002 and T003 own disjoint files and are `[P]`.
- T005 is one commit and must build on its own.

## Phase 1: Baseline (orchestrator)

- [x] **T001** [US1] On the branch, with a clean tree, run `dotnet build -c Release`.
      - Run `dotnet test tests/Integration.Tests -c Release --filter
        "FullyQualifiedName~AppHostCompositionCharacterisationTests|FullyQualifiedName~AppHostStackPersistenceTests|FullyQualifiedName~AppHostE2ESwitchTests|FullyQualifiedName~AppHostReplicaCountTests"`.
        These are `FixtureLogic` and need no Docker and no stack lock.
      - Record the pass counts. Expect five composition lanes and eight persistence facts, plus the two other classes.

      Gate: all green, counts recorded. If anything is already red, stop and report.

## Phase 2: Red first (test-writer)

- [x] **T002** [P] [US1] In `tests/Integration.Tests/AppHostStackPersistenceTests.cs`, add:
      - the `PublishArguments` array;
      - **R1**, the theory `A_published_store_mounts_a_data_volume_at_its_data_directory` with its two cases;
      - **R2**, `The_publish_lane_pins_no_container_lifetime_and_composes_no_pgadmin`.

      Write them exactly as plan §Phase 4a describes, reusing the class's existing `ComposedResourcesAsync` and `PersistentResourceNames`.
      **Change no existing member**, including `AssertVolumesMounted`, whose message names the developer lane. Add a short doc comment
      saying which is red and which is a guard, in the class's existing style, with no spec or issue numbers in the text.

      Gate: builds; both R1 cases fail by assertion on an empty target list; R2 passes; the eight existing facts pass. Depends on T001.
- [x] **T003** [P] [US1] Hand-edit `tests/Integration.Tests/AppHostComposition/Publish.snapshot.txt`. Insert exactly the two lines in
      plan §Phase 4a S1, copied from `Developer.snapshot.txt:42` and `:94` with the index renumbered to `[8]` and `[6]`.
      - No other byte changes.
      - The other four snapshot files are untouched.
      - You may confirm the lines by rendering from a scratch application of plan §1-§2, as long as that scratch edit is reverted and
        never committed.

      Gate: the `Publish` lane fails at line 40, snapshot 1016 lines against composed 1014; the other four lanes pass. Depends on T001.
- [x] **T004** [US1] Commit T002 and T003 together:
      - one `test(apphost): …` commit, for example *"the publish lane gives postgres and rabbitmq a data volume (red)"*;
      - the body states that the Publish snapshot edit is a declared consequence and not a refactor's drift, as `c9be943f` did;
      - staged by path, no `--no-verify`.

      Return the verbatim output of R1 (both cases) and S1 red, plus R2 and the four lanes green.
      Gate: the commit builds on its own; the red is by assertion, not by a compile error. Depends on T002 and T003.

## Phase 3: Fix (infra-engineer; edits no test and no snapshot)

- [x] **T005** [US1] One commit, `fix(apphost): publish mode gives postgres and rabbitmq a data volume`.
      - Create `src/AppHost/PublishLanePersistence.cs` with the two extensions in plan §1.
      - Add the two call lines in `src/AppHost/AppHost.cs` after `:111` and `:128` (plan §2).
      - Keep comments to a short *why* (FR-008).

      Gate:
      - R1, R2 and S1 green;
      - T001's whole set green and **unmodified** (`git diff <T004>..HEAD -- tests/` is empty);
      - `dotnet build -c Release` with no new warnings: compare against T001's build, since `src/AppHost` already carries advisory S138
        and S107 warnings that must not grow.

      Depends on T004.
- [x] **T006** [US2] **(Only if Q1 = K-A.)** One commit, `docs(apphost): say what publish mode leaves Keycloak without`. Add the two-line
      comment from plan §3.
      Gate: all five snapshot lanes and all persistence tests pass **unmodified**. That is characterisation, observed green before the
      edit (T005's run) and after. Depends on T005.
- [x] **T007** [US1] Run `dotnet format --verify-no-changes` on `src/AppHost` and `tests/Integration.Tests`, then re-run T001's filter.
      Gate: clean and green; each of T004, T005 and T006 builds on its own (`git rebase -x "dotnet build -c Release" origin/develop` or
      equivalent). Depends on T005, and on T006 if present.

## Phase 4: Verify (orchestrator)

- [x] **T008** [US1] Counterfactuals M1-M5 from plan §Counterfactuals. Apply each on a scratch copy of the green tree, run T001's filter,
      record that exactly the predicted tests go red and the predicted ones stay green, then revert.
      Gate: every mutant matches the table. A mutant that leaves its target test green is a finding against the test; report it, and
      do not weaken the mutant. Depends on T007.
- [x] **T009** [US1] Phase 5 per plan §Phase 5, steps 1-5.
      - Write the note to `specs/527-the-published-stores-keep-their-data/verification.md` and to the PR.
      - Include the manifest diff (develop against branch) and the RabbitMQ restart/recreate observations.
      - Remove every `v527-*` container and volume.

      Gate: the manifest diff is exactly `postgres.volumes` and `rabbitmq.volumes`, and the postgres row survives recreation. If RabbitMQ
      differs from the Edge Case, update the spec's Edge Case through the orchestrator and say so in the note. Depends on T008.

## Phase 5: Review and PR (orchestrator)

- [x] **T010** Phase 6: `/code-review` and the infra-reviewer brief on the diff. Resolve the findings, or accept them in writing. *(done 2026-12-17. Infra review: no blockers. Fixed: IR-1 RabbitMQ hostname comment, IR-3 TimescaleDB tag trap, IR-5 `isPublishMode`, IR-9 lane comment (`3bc7d6f1`), IR-2 and IR-8 records (`94b6743d`), IR-7 M4b observed red. Accepted: IR-6, and R1's prose (frozen test text). `/code-review`: CR-1, pinning a RabbitMQ node name, is left to #1015 as a deployment value; CR-2 refuted, the publish hash uses the project name; CR-3, password rotation, goes in the #1015 hand-off. Record: `_lane/review_3328.md`.)*
      Depends on T009.
- [ ] **T011** Phase 7: open the PR against `develop` (`gh pr create --base develop`).
      - The body quotes T004's red output and T005's green.
      - It states the snapshot edit as declared, and lists the characterisation set.
      - It says "§IV: no leg".

      Then:
      - **F1** is already filed as **#3435**. Link it from the PR; do not open a duplicate.
      - **Under K-A**, comment on #1015, cross-referenced from #2878, with: Keycloak's three missing publish settings and the two observed
        refusals (spec claim 4); the RabbitMQ node-name Edge Case (a recreate without a stable hostname orphans the old node's directory, phase 5); the volume name's real risks (an AppHost project rename, an Aspire change to the publish hash); the TimescaleDB tag trap (a `-pg18` tag needs an explicit mount target); and the stale-volume traps (passwords rotated after first boot are ignored by both stores; the dead-letter age-out policy is applied `OnResourceReady`, which never runs in publish).
      - **Report F2** (ADR-0033 and ADR-0029 list a container-smoke gate `ci.yml` does not run) to the owner in the PR body, because the
        lane may not amend an ADR.

      Depends on T010.

## §If Q1 = K-B

**Not planned in detail until the owner picks scope** (Keycloak only, or every publish until #1015) **and mechanism.**
- **Composition throw.** It needs owner approval to replace the `Publish` characterisation lane. T002/T003 are replaced by one red test
  asserting the refusal; T005 is unchanged and inert; T006 is dropped; T009 step 1 becomes "both publish routes fail with the message".
- **Publish-time step.** Add T0xx (infra-engineer, research) to confirm the pipeline API on Aspire 13.6.5 and its pragma, and a red
  integration test that runs the publish operation and asserts a non-zero exit and the message. T002-T005 stand.

Either way, plan §If Q1 = K-B is expanded and the spec gains a US for the refusal before any task runs.
