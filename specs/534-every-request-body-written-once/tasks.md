# Tasks 534: Integration tests write every request body once, typed, and show it unchanged

**Spec**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **ADR**: ADR-0195 (Accepted 2026-12-19) |
**Issues**: #3493 (feature-level), and one issue per slice, #3494 to #3505. No per-task issues.

**Placeholders.** `#3493` and `#3494`…`#3505` stand for issue numbers that do not exist yet. T002 files the issues and T003
replaces the placeholders in this file, in this branch, before its PR opens.

**Board.** The phase-3 gate is that #3493 is on Project #13. This agent creates no issue, label or board card. T001-T002 do,
and the orchestrator runs them.

**Two lanes** (gate 2, Q2):
- **S0 is supervised.** Its issue never carries `agent:ready`. A human runs it and decides its control.
- **S1-S11 are lane slices** (ADR-0144). Each is enrolled only when everything it depends on has merged (T004).

**Phase 4a colour, per slice.** The architect declares it here, at phase 3. Ambiguity would resolve to red.

| Slice | Story | Colour | Red part | Characterisation part |
|---|---|---|---|---|
| S0 | US0 | **red** | recorder facts, comparison program facts | the existing suite green with the recorder on; `FixtureRetryPolicyTests` unmodified |
| S1 | US1 | **two colours, in order** | the canonical comparer's sample facts | camera row-A pins, inventory, test list, trx, request log |
| S2 | US5 | **red** | scanner sample-source facts | none (the real-tree test is the guard's data, not evidence) |
| S3-S11 | US2, US3, US4 | **characterisation** | none | row-A pins, inventory, test list, trx, request log |

- A red fact must fail **by assertion**, quoted verbatim. A compile error is not red.
- A characterisation pin must be observed **green before its builder exists**. An assertion statement that would have to change
  is evidence that behaviour moved: block, do not adjust (ADR-0144).
- A red fact that arrives green is a phase-4 failure. Stop and report it.

**Roles**:
- **test-writer**: pins (row A), red facts, `assertions.sh`. It edits no builder, helper or migrated call site.
- **backend-engineer**: skeletons, builders (row B), wire files, helpers, migrations, allow-list entries, the comparison
  program. Its brief is the test-writer's verbatim output. It edits no pin's row A and no red fact.
- **infra-engineer**: S0's two `ci.yml` lines (T011).
- **orchestrator**: baselines, scratch-branch dispatches, PRs, the merge condition, enrolment.
- **human**: S0's control decisions (T013, T014, T018), S0's merge, and this branch's merge.

**Skeletons before red** (S0, S1 and S2). The test-writer may not write "even a stub" (`.claude/agents/test-writer.md:29`). So
where a red fact needs a type that does not exist, the engineer declares it first. That is a `chore` commit whose bodies
return the no-op answer, so the facts compile and fail on behaviour. Precedent: spec 504, `03c86402`. The orchestrator runs
those tasks **before** the test-writer, in the order below.

**Forbidden in every task**:
- any file under `src/`, `apps/`, `e2e/`, `docs/adr/**`, `.specify/**`, `.claude/**` or `CLAUDE.md`;
- the raw set (spec §6.1):
  - `LayoutComposition/AbsentLayoutBodyMembersAreRefusedIntegrationTests.cs`;
  - `Identity/AbsentDeviceIdentifierIsRefusedIntegrationTests.cs`;
  - `EventIngestion/MissingPayloadIsRefusedIntegrationTests.cs`;
  - `EventIngestion/MissingPayloadIsDeadLetteredIntegrationTests.cs`;
  - `OverlayDesigner/OverlayGeometryValidationIntegrationTests.cs:170`;
  - `EventIngestion/AnonymousIngestIsRefusedTests.cs:55`;
- `Fixtures/FixtureRetryPolicyTests.cs`, `Fixtures/AspireFixture*.cs` and `Fixtures/RuleRequests.cs`;
- any change to an assertion statement (except under spec §5.2's inline-body rule); renaming, deleting, skipping or re-categorising a test;
- moving a request or a serialisation across a stopwatch boundary (spec §6.5); adding a default `fabId` (spec §6.4); moving a
  site onto a version-reading helper (spec §6.3);
- `ci.yml` outside T011, and a shard filter outside T010 and T023;
- `noise-register.json` or a role outside S0. A missing role blocks the slice, and is added supervised, never in the PR it
  would clear (spec §8, rule 0);
- raising an allow-list entry, or editing `IntegrationRequestBodyTests`' class list after S2;
- a new package, a suppression, an analyzer change, a lowered threshold, or `--no-verify`.

**Ticking.** No slice edits this file during the run, because the slices of a batch would all hold it. Progress lives on
#3493's checklist and on the board. S11's PR ticks every task in this file (T106).

Legend:
- `[P]`: owns files disjoint from every other `[P]` slice of its batch (ADR-0109, plan *Disjointness*).
  - Batch A: S4, S5 and S6. Batch B: S7 and S8.
  - Everything else is serial.
- **Foundational**: Phase 0, S0 and S1 block everything. S2 blocks S3, and S3 blocks both batches (plan *Order*).

## Evidence, defined once

Each slice's tasks name these instead of restating them.

- **E1, assertion inventory** (spec §5.2). For each file the slice will touch, on the base and after:
  ```sh
  sh specs/534-every-request-body-written-once/assertions.sh <file> > <scratch>/<name>.base.inv
  shasum -a 256 <scratch>/<name>.base.inv <scratch>/<name>.after.inv
  ```
  The two inventories must be byte-identical, with one exception, the **consolidation rule** (decided at the Phase 3 gate):
  - A file in which a private copy is replaced by a call to a shared helper may differ only by **removals**.
  - Every removed line must appear in that copy's E6 check inventory.
  - The helper's file gains exactly that check inventory, once.

  No other normalisation is allowed. A changed hash outside the rule blocks the slice.
- **E2, test list** (spec §5.4). No Docker needed:
  ```sh
  dotnet test tests/Integration.Tests/SmartSentinelEye.Integration.Tests.csproj -c Release --list-tests | sort
  ```
  Run it on the base and after. `diff` shows only added lines, and each added line is a new `…PinTests` method or a harness
  fact this slice owns.
- **E3, pins** (no Docker):
  ```sh
  dotnet test tests/Integration.Tests/SmartSentinelEye.Integration.Tests.csproj -c Release \
    --filter "Category=FixtureLogic&FullyQualifiedName~SmartSentinelEye.Integration.Tests.Builders."
  ```
- **E4, row A unchanged**: `git diff <row-A commit> HEAD -- <pin files>` shows added lines only.
- **E5, trx tally** (spec §5.4). Read it from the two runs the merge condition downloaded (`<out>/base`, `<out>/slice`; T009):
  ```sh
  for side in base slice; do
    echo "== $side"
    find "<out>/$side" -name '*.trx' -exec grep -ho '<UnitTestResult [^>]*>' {} + \
      | sed -nE 's/.*testName="SmartSentinelEye\.Integration\.Tests\.(<Folder>)\.([A-Za-z0-9_]+)\..*outcome="([A-Za-z]+)".*/\2 \3/p' \
      | sort | uniq -c
  done
  ```
  Every migrated class reports only `Passed`, on both sides, with equal counts. New pins are the exception.
- **E6, §5.3 tables**. For each consolidated family, one table per copy and one for the helper, holding:
  - the request sequence: method, path template, query, `Idempotency-Key`, `If-Match`, `If-None-Match`, principal;
  - the check inventory: every `Should*`, `EnsureSuccessStatusCode()` and `throw`, as E1's extractor prints them.

  A copy moves onto the helper **only if both tables equal the helper's, as text**. A check that differs only by a local's
  name is not equal. Otherwise the shared code stops at the body, or returns the `HttpResponseMessage`, and the call site
  keeps its own check.
- **E7, deliberate breaks** (spec §5.3; ADR-0162 §6). One per helper the slice **extracts**:
  - a helper that asserts gets its check altered;
  - a helper that asserts nothing gets its path altered.

  All of a slice's breaks go on one scratch branch, `scratch/534-<slice>-breaks`, one commit each. One run observes them:
  ```sh
  gh workflow run ci.yml --ref scratch/534-<slice>-breaks
  ```
  A dispatch is not fail-fast (`ci.yml:317`), so every shard reports. Quote each expected failure with the run id, then delete
  the branch. The PR branch never carries a break.
- **MC, the merge condition** (ADR-0195 §7; plan *The merge condition*; `.claude/commands/next-issue.md` §7). Verbatim on every
  slice issue labelled `merge:request-log`:

  > **Merge condition (ADR-0195; spec 534 FR-014).** When `verdict` is green on the head SHA, run
  > `node scripts/request-log-compare.mjs --pr <PR> --out <dir>` and post its summary on the PR.
  > - **Exit 0**: merge as usual.
  > - **Exit 1**: do not merge. Comment the summary and `<dir>/diff.txt` on this issue, add `agent:blocked`, and move the card
  >   to Todo. Do not retry: a difference is evidence that behaviour moved, and no rule may be adjusted to clear it.
  > - **Exit 2**: complete the input it names once, then run it again. Rebase onto `develop`, or wait for or dispatch the base
  >   run. A second exit 2 → `agent:blocked` with both outputs.

**Phases 5 and 6, per slice.** There is no application to run.
- **Phase 5** is local: E1, E2, E3, `dotnet build -c Release` clean, and Architecture.Tests green. The end-to-end evidence
  (MC and E5) needs the PR's CI run. It is posted on the PR before the merge, never after.
- **Phase 6** is `/code-review` plus `backend-reviewer`. S0 adds `infra-reviewer`, for `ci.yml`.

## Phase 0: Filing, this branch, enrolment (orchestrator)

- [x] **T001** Create the label `merge:request-log`, with the description "Merges only on a clean request-log comparison
  (ADR-0195 §7)". Nothing else creates it.
- [x] **T002** File the issues from `.claude/worktrees/_lane/534_issues/`, in this order: `FEATURE.md`, then `S0.md` to
  `S11.md`.
  - Line 1 of each draft is the title, and line 2 is its labels. The body starts at line 4.
  - The order matters: the lane takes the oldest eligible issue first (`/next-issue` §0).
  - Substitute each placeholder as its issue exists. When all twelve slices are filed, edit #3493's checklist.
  - Add all 13 to Project #13 with status Todo. Then verify with `--limit 2000`.
  - **No draft carries `agent:ready`**, and none is added here.
- [x] **T003** In this branch, replace every placeholder in this file with its issue number. Commit
  `docs(spec): 534 issue numbers`. Open this branch's PR, which is documentation-only (phases 4-6 skipped). A human merges it.
  It carries ADR-0195's acceptance and the lane-brief paragraph, so it **must merge before S0 is cut**.
- [x] **T004** (recurring) Enrol a lane slice, with `gh issue edit <N> --add-label agent:ready`, only when:

  | Slice | Enrol when merged | Also |
  |---|---|---|
  | S1 | S0 | T018's post-merge control exited 0 |
  | S2 | S1 | |
  | S3 | S2 | |
  | S4, S5, S6 | S3 | all three together (batch A, the cap of three parked PRs) |
  | S7 | S5 and S6 | |
  | S8 | S4 | |
  | S9 | S7 and S8 | |
  | S10 | S9 | |
  | S11 | S10 | |

  A slice enrolled early is cut from a `develop` that lacks the builder it reuses, and its build fails.

## S0 (US0): the recorder and the comparison program — #3494, supervised

**Owns**:
- `Fixtures/FixtureHttpClients.cs` and new `Fixtures/RequestLog/**`;
- one clause in one `ci-shards/shard-<k>.filter`, and `ci-shards/README.md`;
- two lines of `.github/workflows/ci.yml`;
- `scripts/request-log-compare.mjs`, `scripts/request-log-compare.test.mjs` and `scripts/fixtures/request-log/**`.

Paths are under `tests/Integration.Tests/` unless they start with `.github/` or `scripts/`.

- [x] **T005** [US0] (orchestrator) **Baseline.**
  - Run `git fetch origin && git switch -c test/<S0>-request-log origin/develop`.
  - Run `dotnet build -c Release`.
  - Run `dotnet test tests/Integration.Tests/SmartSentinelEye.Integration.Tests.csproj -c Release --no-build --filter
    "Category=FixtureLogic"` and `pnpm test:guards`, and record the counts.
  - Save E2.
  - **Gate**: all green and the counts recorded. If anything is red already, stop.
- [x] **T006** [US0] (backend-engineer) **Skeleton.** Commit
  `chore(integration): declare the request recorder and the comparison program so their tests compile and fail on behaviour`.
  - `Fixtures/RequestLog/`: the recorder handler, `RecordRequestsPerTestAttribute`, the role set and the sink, each with a
    no-op body.
  - `FixtureHttpClients.Configure(IHttpClientBuilder, <sink>)`: an overload that installs nothing.
  - `scripts/request-log-compare.mjs`: it exports the entry points the facts will call, reports every test `identical`, and
    exits 0.
  - **Gate**: the build is clean. Every existing FixtureLogic fact and `pnpm test:guards` are green. No run installs anything.
  - Depends on T005.
- [x] **T007** [US0] (test-writer) **Red.** Write the facts in plan *S0, Red tests*:
  - `Fixtures/RequestLog/*Tests.cs` (`Category=FixtureLogic`):
    - the scope reaches the test body;
    - a task started before the test is not attributed to it;
    - a retried GET is recorded once;
    - a failing POST is recorded once and attempted once;
    - `JsonContent` is not buffered;
    - each role R1-R7, including `<id#2>` for a reference that changes identity;
    - no raw bearer, Basic credential, key or JWT survives;
    - with no `INTEGRATION_REQUEST_LOG`, nothing is installed.
  - `scripts/request-log-compare.test.mjs`:
    - one case per outcome class and per exit code;
    - `0.5` against `0.50`;
    - an added header;
    - a dropped request;
    - a test present in one log only;
    - a missing shard;
    - a malformed line.
  - `scripts/fixtures/request-log/**`: a trx sample trimmed from a real `integration-test-results-<n>-of-4` artifact [OPEN-4].
  - Run:
    ```sh
    dotnet test tests/Integration.Tests/SmartSentinelEye.Integration.Tests.csproj -c Release \
      --filter "Category=FixtureLogic&FullyQualifiedName~SmartSentinelEye.Integration.Tests.Fixtures.RequestLog."
    node --test scripts/request-log-compare.test.mjs
    ```
  - **Gate**: every fact fails by assertion, or is declared a **guard** with a one-line reason (for example "nothing installed"
    is green against a no-op). Quote the output verbatim. Commit
    `test(integration): the request recorder and its comparison are specified (red)`.
  - Depends on T006.
- [x] **T008** [US0] (backend-engineer) **Recorder**, as plan *S0, Recorder* specifies:
  - the recorder is outermost, ahead of `AddStandardResilienceHandler`;
  - attribution comes from the `AsyncLocal` scope, set in `Before` and flushed in `After`;
  - the target is resolved in `After`, against `DistributedApplicationModel`;
  - body capture follows plan *S0, Recorder, Body*;
  - roles apply in the plan's order;
  - lines use the plan's format;
  - the log goes to `TestResults/request-log/shard-<n>.jsonl`.

  **Gate**: T007's C# facts are green and unmodified, and so are `FixtureRetryPolicyTests`. Depends on T007.
- [x] **T009** [US0] (backend-engineer) **Comparison program**, as plan *S0, The comparison program* and *What `--pr` does*
  specify:
  - the join on trx `Passed`;
  - the per-test order (identical → register → allowed → different);
  - numbers compared by token text;
  - the Markdown summary and `<out>/diff.txt`;
  - exit codes 0, 1 and 2;
  - the modes `--pr`, `--runs` and directory;
  - the base-run dispatch.

  It keeps the two downloads in `<out>/base/` and `<out>/slice/`, so E5 reads the files the comparison read. That is a
  refinement of the plan's "temporary directory".

  **Gate**: T007's node facts are green and unmodified, and `pnpm test:guards` is green. Depends on T007.
- [x] **T010** [US0] (backend-engineer) **Shard clause.**
  - Append `|FullyQualifiedName~SmartSentinelEye.Integration.Tests.Fixtures.RequestLog.` to the shard with the fewest tests in
    E2.
  - `grep -rn "Integration.Tests.Fixtures.RequestLog" tests/Integration.Tests/ci-shards` names that one clause.
  - Add one sentence to `ci-shards/README.md`: a namespace clause is class membership for every class in the namespace.
  - Depends on T007.
- [x] **T011** [US0] (infra-engineer) **The two `ci.yml` lines** (plan *S0, ci.yml*):
  - in the "Run integration tests" step (`:349`), before its `dotnet test` (`:454`):
    `export INTEGRATION_REQUEST_LOG="$GITHUB_WORKSPACE/tests/Integration.Tests/TestResults/request-log/shard-${{ matrix.shard }}.jsonl"`;
  - `**/TestResults/request-log/*.jsonl` in the `integration-test-results-*` upload's `path:` list.

  **Gate**: `git diff origin/develop -- .github/workflows/ci.yml` is exactly two added lines, and `IntegrationTestSelectionTests`
  is green and unmodified. Depends on T008.
- [x] **T012** [US0] (orchestrator) **PR.** Open it with `gh pr create --base develop`. Its body quotes:
  - T007's verbatim red and its guard list;
  - T008's and T009's green;
  - the PR run green with the recorder on, `FixtureRetryPolicyTests` among the passes, and the timing tests of spec §6.5 green;
  - the shard guard's `OK: <n> tests, covered exactly once each across 4 shards.` line. A timed-out guard (#3480) is not an
    `OK`: re-run it.

  The body says `Part of #3493`. Depends on T008-T011.
- [x] **T013** [US0] (human; orchestrator runs the commands) **The control** (plan *S0, The control*):
  1. Run `gh workflow run ci.yml --ref test/<S0>-request-log` on the PR's head.
  2. When both runs are green, run `node scripts/request-log-compare.mjs --runs <pr-run> <dispatch-run> --out <dir>`.
  3. Each difference becomes a role or a noise-register entry, decided by the human and committed with both run ids in its
     commit message. The head has then moved, so start again from step 1 (two new runs).
  4. Repeat until it exits 0.

  **Gate**: quote the final exit-0 summary on the PR, with a table of every entry added and its run ids. Depends on T012.
- [x] **T014** [US0] (human) **Counterfactual on real logs.**
  - On `scratch/534-S0-counterfactual`, cut from S0's head, add one header to one request in one test.
  - Dispatch a run and compare it with `--runs <S0 head run> <scratch run>`.
  - **Gate**: exactly that test is `different` (exit 1). Quote the result, then delete the branch. Depends on T013.
- [x] **T015** [US0] (human) **Phase 5, recorder cost** (plan R6).
  - Locally, with Docker, run `CameraCatalog/CommandLatencyTests` once with `INTEGRATION_REQUEST_LOG` set and once without.
  - Quote both timings in the verification note. Depends on T013.
- [x] **T016** [US0] (orchestrator) **Phase 6**: `/code-review`, `backend-reviewer` and `infra-reviewer`. Findings are resolved or
  accepted in writing. Depends on T013.
- [x] **T017** [US0] (human) **Merge S0** on green.
  - It carries no `merge:request-log`: its proof is its own control (T013, T014).
  - Rebase any parked branch afterwards (CLAUDE.md). Depends on T014-T016.
- [x] **T018** [US0] (human; orchestrator runs the commands) **Post-merge control** (spec §0 item 2).
  - Compare the `develop` push run of S0's merge commit with S0's last PR run, using `--runs`.
  - **Exit 0** → post the summary on #3493, and T004 may enrol S1.
  - **Otherwise**, the role or register entry it needs lands as its own supervised PR. Repeat this task on that PR's merge
    commit.

  Depends on T017.

## S1 (US1): the pin harness and cameras — #3495

**Owns**:
- new `Builders/WireEquivalence/**` and `Builders/CameraCatalog/**`;
- one shard clause (T010's README sentence already covers a namespace clause);
- `CameraCatalog/**`;
- `Fixtures/LayoutRequests.cs`, the `RegisterCameraAsync` body only;
- new `Fixtures/CameraRequests.cs`;
- `specs/534-every-request-body-written-once/assertions.sh`.

- [x] **T019** [US1] (orchestrator) **Baseline.**
  - Cut the branch from `origin/develop` and run E2.
  - Name the base run: `develop`'s tip push run, which must have four `integration-test-results-*` artifacts holding a
    `request-log/shard-<n>.jsonl` each.
  - **Gate**: all four logs exist. If not, dispatch the tip's full run first (plan *A missing base run*).
- [x] **T020** [US1] (test-writer) **`assertions.sh`**: 227's extractor plus `EnsureSuccessStatusCode()` and `Assert.`, matched
  like `.Should` (plan *Phase-4a evidence*).
  - Commit it alone, then capture E1 for `CameraCatalog/**` and `Fixtures/LayoutRequests.cs` at that commit.
  - Do not edit 227's script. State the extension in the PR. Depends on T019.
- [x] **T021** [US1] (backend-engineer) **Skeleton.** Commit
  `chore(integration): declare the wire-equivalence harness so its tests compile and fail on behaviour`.
  - `CanonicalJson` compares by ordinal text;
  - `WirePin` calls it;
  - the wire-rules reader returns no rules.

  Depends on T020.
- [x] **T022** [US1] (test-writer) **Comparer red.** Write `Builders/WireEquivalence/*Tests.cs` (`Category=FixtureLogic`)
  covering:
  - reordered members are equal (N1);
  - an escaped string equals its literal (N2);
  - absent ≡ `null` only on an `absentEqualsNull` path, and different elsewhere (N3);
  - order inside a `verbatim` member is kept;
  - `0.5` ≠ `0.50` and `48` ≠ `48.0`;
  - arrays compare in order.

  Run E3. **Gate**: each fact fails by assertion against the skeleton, or is declared a guard. Against ordinal text, for
  example, `0.5` ≠ `0.50` arrives green. Quote the output. Commit `test(integration): the wire-equivalence comparer (red)`.
  Depends on T021.
- [x] **T023** [US1] (backend-engineer) **Comparer green and the shard clause.**
  - Implement plan *S1, Builders/WireEquivalence*. The reader finds wire files from the source tree, as the `RepositoryRoot()`
    helpers do, and the project file is not edited.
  - Append `|FullyQualifiedName~SmartSentinelEye.Integration.Tests.Builders.` to the shard with the fewest tests.
    `grep -rn "namespace SmartSentinelEye.Integration.Tests.Builders"` must list only new files.
  - **Gate**: T022's facts are green and unmodified. Depends on T022.
- [x] **T024** [US1] (test-writer) **Row-A camera pins** (characterisation).
  - Cover `POST /cameras` (1 shape) and `PATCH /cameras/{id}` (2 shapes), each with row A copied verbatim from a cited
    `file:line` at the base, with fixed inputs and an expected JSON literal.
  - Run E3. **Gate**: green before any builder exists. Quote the output. Commit
    `test(integration): pin the camera bodies as they are written today`. Depends on T023.
- [x] **T025** [US1] (backend-engineer) **Builders and row B.**
  - `RegisterCameraBody(Name, RtspUrl)` and `PatchCameraBody(Name?, RtspUrl?)`, with their builders. An unset PATCH member is
    omitted (spec §6.6).
  - Their `.wire.json` files. N3 does not apply to `PatchCameraRequest`.
  - Row B in each pin.
  - **Gate**: E3 green, and E4 shows additions only. Depends on T024.
- [x] **T026** [US1] (backend-engineer) **Counterfactuals M1, M2, M3 and M5** (spec §7 step 4). Observe each locally (build or
  E3), revert it, and quote it. M4 is in S3 (T042). Depends on T025.
- [x] **T027** [US1] (backend-engineer) **`Fixtures/CameraRequests.RegisterAsync(client, body, path, ct)`**. It returns the
  response and asserts nothing.
  - Write E6 for every camera-registration copy in `CameraCatalog/`. 18 copies assert `Created` and 6 call
    `EnsureSuccessStatusCode()`, so each call site keeps its check.
  - `LayoutRequests.RegisterCameraAsync` builds its body through the builder. Its signature and its 53 calls are unchanged.
  - Depends on T025.
- [x] **T028** [US1] (backend-engineer) **Migrate `CameraCatalog/**`.**
  - Each body becomes a builder call, with every site's input expression passed unchanged (spec §5.1).
  - Copies move onto the helper only where E6 is equal.
  - **Gate**: E1 (with the consolidation rule) and E2 hold. A syntax re-count finds 0 anonymous camera bodies and 0
    hand-written camera strings in `CameraCatalog/` (spec §7 step 8). Depends on T026, T027.
- [x] **T029** [US1] (orchestrator, from the engineer's commits) **E7** on `scratch/534-S1-breaks`, with two commits:
  - remove T023's clause: the coverage guard lists the pins as "missing from the shard union";
  - alter `CameraRequests.RegisterAsync`'s path: a consuming test goes red.

  Quote both, then delete the branch. Depends on T028.
- [x] **T030** [US1] (orchestrator) **PR.** Its body quotes:
  - T022's red, then green;
  - T024's green;
  - M1, M2, M3 and M5;
  - E1, E2 and E6;
  - T029;
  - the PR run's shard-guard `OK` line.

  It names the CI-excluded tests touched: none. It says `Closes #3495`, `Part of #3493`, and T019-T031. Depends on T029.
- [x] **T031** [US1] (orchestrator) **MC**, then post E5 for `CameraCatalog` on the PR. Depends on T030.

## S2 (US5): the guard — #3496

**Owns**: `tests/Architecture.Tests/IntegrationRequestBodyScanner.cs`, `IntegrationRequestBodyTests.cs`, and the 15 files
`IntegrationRequestBodyAllowList.<Folder>.cs` (14 folders and the project root). Nothing under `tests/Integration.Tests/`.

- [x] **T032** [US5] (orchestrator) **Baseline.** Cut the branch from `origin/develop`, which now holds S1. Run
  `dotnet test tests/Architecture.Tests -c Release` and record its count.
- [x] **T033** [US5] (backend-engineer) **Skeleton.** Commit
  `chore(architecture): declare the integration request-body scanner so its tests compile and fail on behaviour`.
  - `Scan(sources)` returns no counts, and `ReadSources()` returns nothing.
  - The 15 allow-list classes each hold `(string RelativePath, int Count, string Reason)[] Entries = []`.

  Depends on T032.
- [x] **T034** [US5] (test-writer) **Red.** In `IntegrationRequestBodyTests.cs`:
  - sample-source facts:
    - a body passed to `PostAsJsonAsync` is counted;
    - a brace on the next line is counted;
    - an anonymous object inside a comment is not counted;
    - `new StringContent(` with `"application/json"` is counted;
    - a count below the list fails;
    - a file with a count and no entry fails;
    - an entry for a missing file fails;
  - the real-tree fact, which lists the 15 classes once. Nobody edits that list after S2.

  **Gate**: each sample fact fails by assertion against the skeleton. The real-tree fact is declared a guard: empty against
  empty is green. Quote the output. Commit `test(architecture): integration request bodies are counted per file (red)`.
  Depends on T033.
- [x] **T035** [US5] (backend-engineer) **Scanner.**
  - Model it on `HandlerDeconstructionScanner`, stripping comments and strings through `RepositorySource`.
  - It reads `tests/Integration.Tests/**/*.cs`, minus `Builders/`, `bin/` and `obj/`.
  - **Gate**: the sample facts are green and unmodified. The real-tree fact now fails with "a count but no entry" for each file.
    Quote it. Depends on T034.
- [x] **T036** [US5] (backend-engineer) **Allow-list entries.**
  - Each file gets its counted number and a reason from the closed vocabulary:
    - `raw: spec <n>`;
    - `third-party: Keycloak admin`, `third-party: MediaMTX` or `third-party: RabbitMQ management`;
    - `non-request: <what>`;
    - `not yet migrated: S<n>`, naming the slice from plan *Files owned* that will lower it.
  - `CameraCatalog/` and `Fixtures/LayoutRequests.cs` have no entry after S1.
  - **Gate**: the real-tree fact is green. Depends on T035.
- [x] **T037** [US5] (orchestrator) **PR.** Its body quotes T034's red, T035's real-tree failure and the green. It says
  `Closes #3496`, `Part of #3493`, and T032-T038. Depends on T036.
- [x] **T038** [US5] (orchestrator) **Merge on green** (`/next-issue` §7). S2 carries no `merge:request-log`, because it
  changes no file under `tests/Integration.Tests/`. Depends on T037.

## S3 (US2): layouts, walls, and the first consolidated helpers — #3497

**Owns**:
- `Builders/LayoutComposition/**`;
- `Builders/OverlayDesigner/CreateOverlay*` and `OverlayElement*`;
- `Builders/Identity/EnrollKiosk*`;
- `LayoutComposition/**`, except the raw file;
- `Fixtures/LayoutRequests.cs`;
- new `Fixtures/IdentityRequests.cs`;
- allow-list LayoutComposition.

- [x] **T039** [US2] (orchestrator) **Baseline.** Cut the branch from `origin/develop`. Capture E1 for `LayoutComposition/**`,
  minus the raw file, and for `Fixtures/LayoutRequests.cs`, then E2. Name the base run, as T019 does.
- [x] **T040** [US2] (test-writer) **Row-A pins**, one per (endpoint, shape) met in `LayoutComposition/`, for:
  - `POST /layouts`;
  - `PATCH /layouts/{id}/revisions/{n}`;
  - `POST /walls`;
  - `PUT …/scenes`;
  - `POST …/switch`;
  - `POST /overlays`, the label shape at `OverlayFrameFabScopingIntegrationTests.cs:154`;
  - `POST /kiosks/enroll`.

  Run E3. **Gate**: green, quoted. Commit `test(integration): pin the layout and wall bodies as they are written today`.
  Depends on T039.
- [x] **T041** [US2] (backend-engineer) **Builders and row B** for those seven endpoints.
  - The overlay-create record is complete, and S4 adds pins.
  - Write the `.wire.json` files with the plan's N3 members: `tiles[].overlayIdentifier`, the switch `layout`, and
    `elements[].text` and `fontSizePx`.
  - **Gate**: E3 green, and E4 holds. Depends on T040.
- [x] **T042** [US2] (backend-engineer) **M4**: write `0.50m` for `0.5m` in the overlay-element builder, observe a pin red,
  revert, and quote it. Depends on T041.
- [x] **T043** [US2] (backend-engineer) **`LayoutRequests.PublishedLayoutAsync(client, namePrefix, fab, ct)`**.
  - Write E6 for all four `PublishedLayoutAsync` copies and `CreateAndPublishAsync` (spec §2.3). They check identically, so
    the helper keeps both `EnsureSuccessStatusCode()` calls.
  - Move only the two `LayoutComposition/` copies here (`WallEndpointsTests`, `WallNameCaseInsensitivityIntegrationTests`),
    plus `EditRevisionIntegrationTests.CreateAndPublishAsync` if E6 is equal.
  - Depends on T041.
- [x] **T044** [US2] (backend-engineer) **`LayoutRequests.CreateWallAsync`**. Write E6 for its three copies, and move the two in
  `LayoutComposition/`. The `Automation/` copy moves in S9. Depends on T041.
- [x] **T045** [US2] (backend-engineer) **`Fixtures/IdentityRequests.EnrollKioskAsync`**.
  - Write E6 for all eight copies: six in `Identity/`, `Automation/RuleSwitchesAWallIntegrationTests.cs:637` and
    `LayoutComposition/WallEndpointsTests.cs:487`.
  - If they differ, the helper returns the response and asserts nothing.
  - Move the `LayoutComposition/` copy only. S7 and S9 move the others. Depends on T041.
- [x] **T046** [US2] (backend-engineer) **Migrate `LayoutComposition/**`**, minus the raw file, and the remaining bodies of
  `Fixtures/LayoutRequests.cs`.
  - **Gate**: E1 (with the consolidation rule) and E2 hold.
  - Lower allow-list LayoutComposition to the residual count, with reasons. The real-tree fact is green.
  - Depends on T042-T045.
- [x] **T047** [US2] (orchestrator, from the engineer's commits) **E7** on `scratch/534-S3-breaks`, one break each for
  `PublishedLayoutAsync`, `CreateWallAsync` and `EnrollKioskAsync`. Quote them, then delete the branch. Depends on T046.
- [x] **T048** [US2] (orchestrator) **PR.** Its body quotes:
  - T040's green;
  - M4;
  - E1, E2 and E6, one table per family;
  - T047.

  It names the CI-excluded tests touched: none. It says `Closes #3497`, `Part of #3493`, and T039-T049. Depends on T047.
- [x] **T049** [US2] (orchestrator) **MC**, then E5 for `LayoutComposition`. Depends on T048.

## S4 [P] (US3): OverlayDesigner — #3498, batch A

**Owns**:
- `Builders/OverlayDesigner/EditOverlayDraft*`, and new pins for overlay-create shapes S3 did not pin;
- `OverlayDesigner/**`, except `OverlayGeometryValidationIntegrationTests.cs:170`;
- `Fixtures/OverlayRequests.cs`;
- allow-lists OverlayDesigner and Fixtures.

- [x] **T050** [P] [US3] (orchestrator) **Baseline**: E1 for the owned test files and `Fixtures/OverlayRequests.cs`; E2; and the
  base run.
- [x] **T051** [P] [US3] (test-writer) **Row-A pins**:
  - `PATCH /overlays/{id}/revisions/{n}`, 6 shapes;
  - every `POST /overlays` shape met in `OverlayDesigner/` without a pin (8 across the suite).

  Run E3. **Gate**: green, quoted. Commit `test(integration): pin the overlay bodies as they are written today`. Depends on T050.
- [x] **T052** [P] [US3] (backend-engineer) **`EditOverlayDraft` builder and row B.**
  - Set the overlay-create builder's defaults to the four byte-identical `SampleLabelBody` copies (spec §2.2).
  - **Gate**: E3 green, and E4 holds. Depends on T051.
- [x] **T053** [P] [US3] (backend-engineer) **Migrate `OverlayDesigner/**`.**
  - The six `SampleLabelBody` copies and two near-copies become builder calls, each with its own values. The parameterised
    copy passes its own text.
  - `OverlayRequests.cs:73-83` and `PublishWithLabelAsync` build through the builder.
  - No send or check moves, so there is no E6 and no E7.
  - **Gate**: E1 byte-identical, and E2 holds. Lower allow-lists OverlayDesigner and Fixtures. Depends on T052.
- [x] **T054** [P] [US3] (orchestrator) **PR.** Its body quotes T051, E1 and E2. CI-excluded tests touched: none. It says
  `Closes #3498`, `Part of #3493`, and T050-T055. Depends on T053.
- [x] **T055** [P] [US3] (orchestrator) **MC**, then E5 for `OverlayDesigner`. Depends on T054.

## S5 [P] (US3): StreamDistribution and ApiGateway — #3499, batch A

**Owns**: `Builders/StreamDistribution/**`, `StreamDistribution/**`, `ApiGateway/**`, and allow-lists StreamDistribution and
ApiGateway.

- [x] **T056** [P] [US3] (orchestrator) **Baseline**: E1 for `StreamDistribution/**` and `ApiGateway/**`; E2; and the base run.
- [x] **T057** [P] [US3] (test-writer) **Row-A pins** for:
  - `POST /streams/authorize`, the shapes met in the owned folders (3 across the suite), including the throttle probe's two
    bodies at `WhepAuthorizeRateLimitTests.cs:660` and `:669`. The recorder cannot see that client (R-1), so its pins are the
    only evidence for it;
  - `POST /streams/kiosk-latency`, 1 shape;
  - every camera shape S1 did not pin.

  Run E3. **Gate**: green, quoted. Commit `test(integration): pin the stream bodies as they are written today`. Depends on T056.
- [x] **T058** [P] [US3] (backend-engineer) **Builders and row B** for the two stream endpoints. **Gate**: E3 green, and E4
  holds. Depends on T057.
- [ ] **T059** [P] [US3] (backend-engineer) **Camera copies.**
  - *Delivered differently: no copy moved; each keeps its own send with a builder body (§5.3 first exit). The owner later chose the second exit from S7 on (#3493), so these remain recorded residuals.*
  - Write E6 for the eight `RegisterAsync` copies in `StreamDistribution/` against `CameraRequests.RegisterAsync`. Move those
    whose E6 is equal.
  - `StreamHealthTransitionTests.cs:204` keeps its copy, with a builder body only (D9, R-9).
  - Depends on T058.
- [x] **T060** [P] [US3] (backend-engineer) **Migrate** `StreamDistribution/**` and `ApiGateway/**`.
  - In `ProvisionedStreamSurvivesGatewayOutageTests.cs:69` and `StreamHealthTransitionTests.cs`, only body expressions change
    (D9).
  - **Gate**: E1 (with the consolidation rule) and E2 hold. Lower both allow-lists. Depends on T059.
- [x] **T061** [P] [US3] (orchestrator) **PR.** Its body quotes T057, E1, E2 and E6. It names the CI-excluded tests touched:
  - `A_stream_row_commits_even_when_the_gateway_is_unreachable`;
  - `Stopping_the_RTSP_source_…`;
  - `Restarting_the_RTSP_source_…`.

  It says `Closes #3499`, `Part of #3493`, and T056-T062. Depends on T060.
- [x] **T062** [P] [US3] (orchestrator) **MC**, then E5 for `StreamDistribution` and `ApiGateway`. Depends on T061.

## S6 [P] (US3): EventIngestion — #3500, batch A

**Owns**:
- `Builders/EventIngestion/**` (six endpoints) and `Builders/Identity/RotateWebhookIntegration*`;
- `EventIngestion/**`, except the raw files, `AnonymousIngestIsRefusedTests.cs:55` and **every MQTT payload line**;
- new `Fixtures/EventRequests.cs`;
- allow-list EventIngestion.

- [x] **T063** [P] [US3] (orchestrator) **Baseline**: E1 for the owned test files, E2, and the base run.
- [x] **T064** [P] [US3] (test-writer) **Row-A pins** for:
  - `POST /events/manual`, the shapes met in `EventIngestion/` (6 across the suite);
  - `POST /webhook-integrations`;
  - `POST /events/webhook/{name}`, 3 shapes;
  - `POST /event-types`;
  - `POST /event-sources`;
  - `PUT …/mode`;
  - `POST /webhook-integrations/{name}/rotate`, from `CrossFabWebhookRotationEffectIntegrationTests.cs:157`.

  Run E3. **Gate**: green, quoted. Commit `test(integration): pin the event-ingestion bodies as they are written today`.
  Depends on T063.
- [x] **T065** [P] [US3] (backend-engineer) **Builders and row B** for the seven endpoints.
  - `payload` is `verbatim` in both event wire files.
  - The N3 members are the manual `occurredAt` and the webhook `kind` and `occurredAt`.
  - **Gate**: E3 green, and E4 holds. Depends on T064.
- [x] **T066** [P] [US3] (backend-engineer) **`Fixtures/EventRequests.IngestManualAsync`**.
  - Write E6 for the five `IngestManualAsync` copies and the three manual `Body(kind)` copies.
  - Move the four `EventIngestion/` copies whose E6 is equal. The `Automation/` copy moves in S9.
  - Depends on T065.
- [x] **T067** [P] [US3] (backend-engineer) **Migrate** the owned files.
  - In `OutboxSurvivesAKillTests.cs:57`, only the body expression changes (D9).
  - MQTT payload lines are not touched (S11).
  - **Gate**: E1 (with the consolidation rule) and E2 hold. Lower allow-list EventIngestion: MQTT and raw entries keep their
    reasons. Depends on T066.
- [x] **T068** [P] [US3] (orchestrator, from the engineer's commits) **E7** on `scratch/534-S6-breaks`, for `IngestManualAsync`.
  Quote it, then delete the branch. Depends on T067.
- [x] **T069** [P] [US3] (orchestrator) **PR.** Its body quotes T064, E1, E2, E6 and T068. It names the CI-excluded test touched:
  `A_revocation_committed_while_the_broker_is_down_…`. It says `Closes #3500`, `Part of #3493`, and T063-T070. Depends on T068.
- [x] **T070** [P] [US3] (orchestrator) **MC**, then E5 for `EventIngestion`. Depends on T069.

## S7 [P] (US3): Identity — #3501, batch B

**Owns**:
- `Builders/Identity/RegisterDevice*` and `Builders/Automation/CreateRule*`;
- `Identity/**`, except the raw file;
- `Fixtures/IdentityRequests.cs`;
- allow-list Identity.

- [x] **T071** [P] [US3] (orchestrator) **Baseline**: E1 for `Identity/**`, minus the raw file, and for
  `Fixtures/IdentityRequests.cs`; E2; and the base run.
- [x] **T072** [P] [US3] (test-writer) **Row-A pins** for:
  - `POST /devices/register`, 2 shapes;
  - `POST /rules`, the shape at `FabGroupClaimIntegrationTests.cs:104`;
  - every shape met in `Identity/` for an endpoint whose builder exists but whose shape has no pin.

  Run E3. **Gate**: green, quoted. Commit `test(integration): pin the identity bodies as they are written today`. Depends on T071.
- [x] **T073** [P] [US3] (backend-engineer) **Builders and row B** for device registration and rule creation. The rule wire file
  lists the seven optional `CreateRuleRequest` members as N3. **Gate**: E3 green, and E4 holds. Depends on T072.
- [x] **T074** [P] [US3] (backend-engineer) **`Fixtures/IdentityRequests.RegisterDeviceAsync`**. Write E6 for the ten copies, and
  move those whose E6 is equal. `IdempotentRegistrationIntegrationTests.cs:37` keeps one key across its two builder calls.
  Depends on T073.
- [x] **T075** [P] [US3] (backend-engineer) **Kiosk copies.** Write E6 for the six `Identity/` `EnrollKioskAsync` copies against
  S3's helper, and move those whose E6 is equal. Depends on T073.
- [x] **T076** [P] [US3] (backend-engineer) **Migrate** `Identity/**`, minus the raw file. The 14 rotation bodies use S6's
  builder. **Gate**: E1 (with the consolidation rule) and E2 hold. Lower allow-list Identity. Depends on T074, T075.
- [x] **T077** [P] [US3] (orchestrator, from the engineer's commits) **E7** on `scratch/534-S7-breaks`, for `RegisterDeviceAsync`.
  Quote it, then delete the branch. Depends on T076.
- [x] **T078** [P] [US3] (orchestrator) **PR.** Its body quotes T072, E1, E2, E6 and T077. CI-excluded tests touched: none. It
  says `Closes #3501`, `Part of #3493`, and T071-T079. Depends on T077.
- [x] **T079** [P] [US3] (orchestrator) **MC**, then E5 for `Identity`. Depends on T078.

## S8 [P] (US3): SystemVariables — #3502, batch B

**Owns**: `Builders/SystemVariables/**`, `SystemVariables/**`, `Fixtures/VariableRequests.cs`, and allow-lists SystemVariables
and Fixtures.

- [x] **T080** [P] [US3] (orchestrator) **Baseline**: E1 for `SystemVariables/**` and `Fixtures/VariableRequests.cs`; E2; and the
  base run.
- [x] **T081** [P] [US3] (test-writer) **Row-A pins** for:
  - `POST /system-variables`, the shapes met in `SystemVariables/` (3 across the suite);
  - `PUT /system-variables/{name}/value`;
  - every other shape met in the owned files without a pin.

  Run E3. **Gate**: green, quoted. Commit `test(integration): pin the system-variable bodies as they are written today`.
  Depends on T080.
- [x] **T082** [P] [US3] (backend-engineer) **Builders and row B.** The define wire file lists `initialValue`, `truthyLabel` and
  `falsyLabel` as N3. **Gate**: E3 green, and E4 holds. Depends on T081.
- [ ] **T083** [P] [US3] (backend-engineer) **`VariableRequests.DefineAsync`** as the family helper.
  - *Delivered differently: `TwoPlaceholdersInOneLabelTests.DefineAsync` and `ResolveOverlayTextTests.DefineNumberAsync` stay private, because each fuses its send and check into one inventory statement (E1/§5.2). Only their bodies became builder calls.*
  - Write E6 for the three `DefineAsync` copies, the two `DefineNumberAsync` copies, and the five `DefineVariableAsync`
    copies, all of which are in `Automation/`.
  - Move only the `SystemVariables/` copies here. S9 and S10 move the rest. The three CI-excluded `DefineVariableAsync`
    copies never move (R-9).
  - Depends on T082.
- [x] **T084** [P] [US3] (backend-engineer) **Migrate** `SystemVariables/**` and the remaining bodies of `VariableRequests.cs`.
  - In `VersionSurvivesARestartTests.cs:273` and `:295`, only body expressions change (D9).
  - **Gate**: E1 (with the consolidation rule) and E2 hold. Lower allow-lists SystemVariables and Fixtures. Depends on T083.
- [x] **T085** [P] [US3] (orchestrator, from the engineer's commits) **E7** on `scratch/534-S8-breaks`, for `DefineAsync`. Quote
  it, then delete the branch. Depends on T084.
- [x] **T086** [P] [US3] (orchestrator) **PR.** Its body quotes T081, E1, E2, E6 and T085. It names the CI-excluded tests
  touched: `The_push_path_survives_a_restart` and `The_snapshot_path_survives_a_restart`. It says `Closes #3502`,
  `Part of #3493`, and T080-T087. Depends on T085.
- [x] **T087** [P] [US3] (orchestrator) **MC**, then E5 for `SystemVariables`. Depends on T086.

## S9 (US3): Automation — #3503

**Owns**: `Builders/Automation/DryRunRule*`, `Automation/**` except the MQTT payload line, and allow-list Automation.

- [x] **T088** [US3] (orchestrator) **Baseline**: E1 for `Automation/**`, E2, and the base run.
- [x] **T089** [US3] (test-writer) **Row-A pins** for:
  - `POST /rules/{name}/dry-run`;
  - every `POST /rules` shape S7 did not pin (2 across the suite);
  - every other shape met in `Automation/` without a pin.

  Run E3. **Gate**: green, quoted. Commit `test(integration): pin the automation bodies as they are written today`.
  Depends on T088.
- [x] **T090** [US3] (backend-engineer) **Dry-run builder and row B.** **Gate**: E3 green, and E4 holds. Depends on T089.
- [x] **T091** [US3] (backend-engineer) **Copies onto existing helpers**, each where its E6 is equal:
  - `PublishedLayoutAsync` and `CreateWallAsync` (S3);
  - `EnrollKioskAsync` at `:637` (S3);
  - `IngestManualAsync` (S6);
  - the two CI-run `DefineVariableAsync` copies, in `EventReachesItsEffectsTests` and `RuleSwitchesAWallIntegrationTests`
    (S8).

  Depends on T090.
- [ ] **T092** [US3] (backend-engineer) **Migrate** `Automation/**`, except `FirstEventSplitTests.cs:123`.
  - *Delivered differently: owner decision (B) on #3493 is a recorded D9 exception. `FirstPublishPerTypeTests.ActivateAsync` takes `CreateRuleBody` instead of `dynamic`, because the `dynamic` read would throw on the record.*
  - In the three Measurement files (plan *Tests CI never runs*), only body expressions change. Their `DefineVariableAsync`
    copies stay (R-9).
  - `RuleFabResolutionIntegrationTests.cs:63` keeps its client and query.
  - **Gate**: E1 (with the consolidation rule) and E2 hold. Lower allow-list Automation. Depends on T091.
- [x] **T093** [US3] (orchestrator) **PR.** Its body quotes T089, E1, E2 and E6. It names the CI-excluded tests touched:
  - `Accept_to_decide_p95_stays_within_the_automation_leg_budget`;
  - `Where_the_first_events_seconds_go`;
  - `Whether_the_cost_is_paid_once_per_message_type`.

  It says `Closes #3503`, `Part of #3493`, and T088-T094. Depends on T092.
- [x] **T094** [US3] (orchestrator) **MC**, then E5 for `Automation`. Depends on T093.

## S10 (US3): the sweep, ServiceDefaults, AuditObservability and the Fixtures test classes — #3504

**Owns**: `ServiceDefaults/**`, `AuditObservability/**`, `Fixtures/LogTailDeliversIntegrationTests.cs`, and allow-lists
ServiceDefaults, AuditObservability and Fixtures.

- [x] **T095** [US3] (orchestrator) **Baseline**: E1 for the owned files, E2, and the base run.
- [x] **T096** [US3] (test-writer) **Row-A pins** for every shape met in the owned files without a pin. Run E3. **Gate**: green,
  quoted. If no shape is new, say so: the task is then empty, and that is its evidence. Depends on T095.
- [ ] **T097** [US3] (backend-engineer) **Copies onto existing helpers**, each where its E6 is equal:
  - *Delivered differently: `IngestSpanMeasurement.DefineAsync` did not move, because CI never runs its callers (D9, recorded on #3504); R-9 gains it as a fifth copy.*
  - `PublishedLayoutAsync` (`IdempotencyKeyReuseAcrossContextsIntegrationTests`);
  - `AuditObservability/IngestSpanMeasurement.DefineAsync` → `VariableRequests.DefineAsync`;
  - every camera-registration copy in the owned files → `CameraRequests.RegisterAsync`.

  Depends on T096.
- [x] **T098** [US3] (backend-engineer) **Migrate** the owned files.
  - `IdempotencyKeyReuseAcrossContextsIntegrationTests.cs` keeps the one member that differs between its two bodies. Its
    `SampleLabelBody` passes its own values.
  - In `LogTailDeliversIntegrationTests.cs:271`, only the body expression changes (D9).
  - **Gate**: E1 (with the consolidation rule) and E2 hold. Lower the three allow-lists. Depends on T097.
- [x] **T099** [US3] (orchestrator) **PR.** Its body quotes T096, E1, E2 and E6. It names the CI-excluded test touched:
  `A_restarted_resource_keeps_delivering_to_its_log_tail`. It says `Closes #3504`, `Part of #3493`, and T095-T100.
  Depends on T098.
- [x] **T100** [US3] (orchestrator) **MC**, then E5 for `ServiceDefaults`, `AuditObservability` and `Fixtures`. Depends on T099.

## S11 (US4): MQTT payloads, and the end state — #3505

**Owns**:
- `Builders/EventIngestion/PlantEventPayload*`;
- `Fixtures/PlantFloor.cs`;
- the 10 MQTT payload sites in `EventIngestion/**` and `Automation/FirstEventSplitTests.cs:123`;
- allow-lists EventIngestion, Automation and Fixtures;
- this file, for T106 only.

- [x] **T101** [US4] (orchestrator) **Baseline**: E1 for the eleven files and `Fixtures/PlantFloor.cs`, E2, and the base run.
- [x] **T102** [US4] (test-writer) **Exact-string pins** (characterisation).
  - Cover each MQTT payload shape, with row A copied verbatim from a cited `file:line`.
  - The copies serialise with `JsonSerializerOptions.Default`, so the pin compares the **exact string**, member order
    included, not the canonical form.
  - Run E3. **Gate**: green, quoted. Commit `test(integration): pin the MQTT event payloads as they are written today`.
  - Depends on T101.
- [x] **T103** [US4] (backend-engineer) **`PlantEventPayload(EventId, Kind, OccurredAt, Payload)`**.
  - Declare it in the order the copies write, with members named in wire casing.
  - Add row B.
  - `PlantFloor.Payload` builds through it.
  - **Gate**: E3 green, and E4 holds. Depends on T102.
- [x] **T104** [US4] (backend-engineer) **Migrate the 10 sites.**
  - `MissingPayloadIsDeadLetteredIntegrationTests.cs` is not edited.
  - `FirstEventSplitTests.cs:123` is CI-excluded: only its body expression changes (D9).
  - **Gate**: E1 byte-identical, and E2 holds. Lower the three allow-lists.
  - Depends on T103.
- [ ] **T105** [US4] (backend-engineer) **End-state checks**:
  - *Delivered differently: SC-003 does not hold literally, and SC-006 does not either. SC-003: the remaining private copies, all with builder bodies, are listed with their recorded reasons in S11's PR body (T107). SC-006: two files fall outside its paths, `.claude/commands/next-issue.md` and the extra `ci.yml` lines, and both landed with S0 (#3507).*
  - `grep -rn "not yet migrated" tests/Architecture.Tests/IntegrationRequestBodyAllowList.*.cs` is empty;
  - SC-003: every family listed there has 0 private copies, except the four R-9 copies, each with a builder body;
  - SC-006: `git diff --stat <S0's base>..HEAD` touches only the paths SC-006 names.

  Quote all three. Depends on T104.
- [x] **T106** [US4] (orchestrator) **Tick this file.**
  - Tick every task of S0-S11 that its slice delivered.
  - Leave any task that a slice delivered differently unticked, with a one-line note.
  - The commit is in S11's PR. Depends on T105.
- [ ] **T107** [US4] (orchestrator) **PR.** Its body quotes:
  - T102;
  - E1 and E2;
  - T105.

  It names the CI-excluded tests touched:
  - `Where_the_first_events_seconds_go`;
  - `Accept_to_decide_p95_stays_within_the_automation_leg_budget`, through `PlantFloor.Payload`.

  The request log does not see MQTT, so MC here shows only that no HTTP request moved. The body says `Closes #3505`,
  `Closes #3493`, and T101-T108. Depends on T106.
- [ ] **T108** [US4] (orchestrator) **MC**, then E5 for `EventIngestion` and `Automation`. Close #3493 if `Closes` did not.
  Depends on T107.

## Dependencies and parallelism

```text
T001 → T002 → T003 (this branch merges)
  └─ S0: T005 → T006 → T007 → {T008 ∥ T009 ∥ T010} → T011 → T012 → T013 → {T014 ∥ T015 ∥ T016} → T017 → T018
      └─ S1: T019 → T020 → T021 → T022 → T023 → T024 → T025 → {T026 ∥ T027} → T028 → T029 → T030 → T031
          └─ S2: T032 → … → T038
              └─ S3: T039 → T040 → T041 → {T042 ∥ T043 ∥ T044 ∥ T045} → T046 → T047 → T048 → T049
                  ├─ S4 [P] T050-T055 ┐
                  ├─ S5 [P] T056-T062 ├ batch A
                  └─ S6 [P] T063-T070 ┘
                      ├─ S7 [P] T071-T079 (after S5 and S6) ┐ batch B
                      └─ S8 [P] T080-T087 (after S4)        ┘
                          └─ S9: T088-T094 → S10: T095-T100 → S11: T101-T108
```

- `∥` inside a slice is one engineer working tasks that do not depend on one another. The marker means the files are
  disjoint, not that a second writer is licensed on one branch.
- **Every merge restarts every parked comparison**. Rebase each parked branch (CLAUDE.md), and its MC exits 2 ("rebase
  first") until it is rebased.

**Tasks per slice**:

| Phase 0 | S0 | S1 | S2 | S3 | S4 | S5 | S6 | S7 | S8 | S9 | S10 | S11 | Total |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| 4 | 14 | 13 | 7 | 11 | 6 | 7 | 8 | 9 | 8 | 7 | 6 | 8 | 108 |

## Decided at the Phase 3 gate (2026-12-19)

The owner approved this file and the issue drafts, and answered OPEN-1 to OPEN-3 as recommended. Issues #3493 to #3505 are filed.

- **OPEN-1: the consolidation rule applies.** Assertions may move into a shared helper under E1's rule. Spec §5.2 now says so.
- **OPEN-2: the orchestrator dispatches S1 and S2 in this file's order**, with a skeleton commit before the test-writer and, for S1, a second test-writer round. No brief changes.
- **OPEN-3: `CLAUDE.md` carries a pointer** to ADR-0195 §7 beside "Green merges immediately".

The text below is the record as it stood at the gate.


- **[OPEN-1] The assertion inventory cannot be byte-identical where a copy moves into a helper that asserts.** Spec §5.2 says
  every migrated file's inventory is byte-identical. But a `PublishedLayoutAsync` copy's two `EnsureSuccessStatusCode()`
  calls leave its file when it becomes a helper call, and the extended extractor counts them. E1's consolidation rule is the
  proposal: removals only, each one in that copy's E6 table, and added once in the helper's file. If the human prefers it,
  the strict alternative is that a helper asserts nothing, and every check stays at its call site. Either way spec §5.2
  should say so; it is not edited until the gate answers.
- **[OPEN-2] The lane's phase 4 is one round.** It runs the test-writer, then the engineer. Three slices need a different
  order:
  - S1 and S2 need a skeleton commit by the engineer before the test-writer (T021, T033);
  - S1 needs a second test-writer round, row-A pins after the comparer is green (T024).

  `.claude/agents/test-writer.md:29` asks for such a task. The orchestrator must dispatch in the order this file gives. No
  brief is changed for it.
- **[OPEN-3] `CLAUDE.md` restates "Green merges immediately"** (*The autonomous lane*). It was left to the human, as the plan
  says. The brief and `deliver-board.md` carry the exception.
- **[OPEN-4] T007's trx sample** must be trimmed from a real artifact. The run read at Phase 2 (`50392009392`) expires on
  2027-01-01. Any later `develop` push run serves.
- **Dependency on #3480.** The shard coverage guard can time out at 5 minutes, and `verdict` does not name a timed-out job.
  T012 and T030 quote the guard's `OK` line, so a timeout there is missing evidence and is re-run, never read as a pass.
