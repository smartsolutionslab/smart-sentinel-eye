# Tasks: An Offline stream stays Offline across a restart

**Spec**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Issue**: #3321. No per-task issues.

**Board**: the lane picked #3321 from Project #13 (Todo, `agent:ready`), and that pick presupposes the issue is on the board. This
agent's `gh` token has the scopes `gist`, `read:org`, `repo` and `workflow`, but not `read:project`, so `projectItems` reads back
empty and could not confirm it. The orchestrator holds the card.

**Roles**:
- **test-writer**: T002, T003.
- **backend-engineer**: T004, T005. It receives T003's verbatim output as its brief.
- **verify** (phase 5): T006, T007.
- **orchestrator**: T001, T008, T009.

**Scope** (no other file changes):
- **Production**: `src/StreamDistribution/Infrastructure/HealthWatcher/StreamHealthWatcher.cs`, one branch in `ShouldDeclareOffline`
  (plan §Where the change lives).
- **Tests**: one new file, `tests/StreamDistribution.Infrastructure.Tests/HealthWatcher/StreamHealthWatcherRestartTests.cs`.
- **Not touched**: the `Stream` aggregate, `ReportStreamHealthCommandHandler`, `AuthorizeWhepCommandHandler`, `Log.cs`, DI modules,
  csproj files, `Shared.Contracts`, AppHost, migrations, `tests/Integration.Tests/**` (so no shard filter line), `docs/adr/**`, and
  the constitution.

**Phase 4a colour**:
- **R1 and R2: red (behaviour-changing).** Each must be observed failing on the unfixed code **by assertion**, not by a build error,
  with the failure plan §Tests names, and the output quoted verbatim in the PR. A red test that arrives green is a phase-4 failure:
  stop and report it, do not adjust it.
- **G1-G5: characterisation.** Each must be observed **green** on the unfixed code before the fix, and must pass **unmodified** after
  it. An assertion that has to be edited is evidence the behaviour moved: block, do not adjust.

**Never modified** (the assertions must pass unchanged): plan §Tests "Never modified". In particular, the five existing files in
`tests/StreamDistribution.Infrastructure.Tests/HealthWatcher/`, `StreamTests.cs:177`, `ReportStreamHealthPrecedenceCharacterisationTests`
and `AuthorizeWhepCommandHandlerTests.cs:218`.

**§IV**: `N/A — control-plane health watcher; no leg's per-frame or per-event path changes` (plan §IV).

**Comments**: a short *why* only, with no spec, task or issue numbers in `src` or `tests` (CLAUDE.md comment rule).

**Format**: `[ID] [P?] [Story] Description`. There is one story. Nothing is foundational: no Shared.Kernel, Shared.Contracts or AppHost
work. T002 and T003 share one file and run in order. **T006 is `[P]`**: it is the develop half of phase 5, it owns no file and
needs only a stack, so it can run while T002-T005 run (they boot no stack). T007 needs T004.

**Commits** (ADR-0030; each one builds on its own, ADR-0087):
1. T002: `test(stream-distribution): pin the health watcher's decisions around a restart` (green).
2. T003: `test(stream-distribution): a restarted health watcher keeps an offline stream offline` (red until commit 3; an accepted
   red/green pair, CLAUDE.md "Builds is not passes").
3. T004: `fix(stream-distribution): an offline stream stays offline when the health watcher restarts`.

No `Co-Authored-By`. Never `--no-verify`.

## Phase 1: Baseline (orchestrator)

- [x] **T001** [US1] On the branch with a clean tree, run:
  ```sh
  dotnet build -c Release
  dotnet test tests/StreamDistribution.Domain.Tests -c Release
  dotnet test tests/StreamDistribution.Application.Tests -c Release
  dotnet test tests/StreamDistribution.Infrastructure.Tests -c Release
  ```
  Record the three pass counts. If anything is already red, stop and report it.
  - **Gate**: all green, with the counts recorded.

## Phase 2: Tests first (test-writer)

- [x] **T002** [US1] Create `tests/StreamDistribution.Infrastructure.Tests/HealthWatcher/StreamHealthWatcherRestartTests.cs` with the
  harness from plan §Tests "Harness":
  - `MutableClock`, `StoredStreams`, `RecordingHandler` (a decorator over the real `ReportStreamHealthCommandHandler`), the stub
    gateway, `SweepAsync`, `Restart` and the three seeds.

  Add the five characterisation tests G1-G5, with the names, schedules and assertions in plan §Tests:
  - `An_offline_stream_whose_path_is_ready_after_a_restart_recovers_to_healthy`
  - `A_healthy_stream_whose_path_is_not_ready_after_a_restart_is_degraded_not_offline`
  - `A_degraded_stream_is_not_declared_offline_by_a_restart_until_a_full_window_has_passed`
  - `A_provisioning_stream_seen_for_the_first_time_and_not_ready_is_degraded`
  - `Without_a_restart_a_lost_stream_stays_degraded_for_the_window_then_goes_offline_once`

  Run `dotnet test tests/StreamDistribution.Infrastructure.Tests -c Release --filter "FullyQualifiedName~StreamHealthWatcherRestartTests"`
  on the **unfixed** code and capture the verbatim output.
  - **Gate**: all five green on the unfixed code, and T001's Infrastructure count plus five, all green.
  - Commit 1. Depends on T001.
- [x] **T003** [US1] In the same file, add the two red tests R1 and R2 from plan §Tests:
  - `A_restarted_watcher_declares_a_stream_that_is_still_offline_offline_on_its_first_sweep`
  - `A_stream_offline_across_a_restart_is_never_announced_degraded_and_offline_again`. Put both of its assertions in one
    `ShouldSatisfyAllConditions`, so the red output shows the state sequence and the two announcements together.

  Run the same filter on the unfixed code and capture the **verbatim red output**.
  - **Gate**:
    - R1 fails with `DeclareOffline should be True but was False`.
    - R2 fails with the states `[Degraded, Degraded, Degraded, Offline, Offline]` and two announcements (`Offline → Degraded`, then
      `Degraded → Offline`).
    - G1-G5 are still green.
    - Any other failure shape (a build error, an exception from the harness, a different state sequence) is a stop-and-report, not a
      pass.
  - Commit 2. Depends on T002.

## Phase 3: Fix (backend-engineer)

- [x] **T004** [US1] In `src/StreamDistribution/Infrastructure/HealthWatcher/StreamHealthWatcher.cs`, insert the Offline branch
  between `:235` and `:237`, exactly as plan §Where the change lives shows: after the readiness check and the Healthy/Provisioning
  branch, before the window lookup. Add nothing else; the file's other comments stay as they are.
  - **Gate**:
    - `dotnet build -c Release` is clean, with no new warnings.
    - R1 and R2 are green, and G1-G5 are green and **unmodified** (`git diff` on the test file is empty since commit 2).
    - T001's three projects are green.
    - `dotnet format --verify-no-changes` reports nothing for the two touched files.
  - Commit 3. Depends on T003.
- [x] **T005** [US1] Counterfactuals, as plan §Tests "Counterfactuals" lists. Apply each mutant to the fixed code, run the class,
  quote the output, and revert with `git checkout -- src/StreamDistribution/Infrastructure/HealthWatcher/StreamHealthWatcher.cs`:
  - **M1**: the branch moved above the readiness check. Expected: G1 red.
  - **M2**: the branch removed and `:239-240` changed to `return true;`. Expected: G3 red, with R1 and R2 green.
  - **M3**: the branch widened to `Offline || Degraded`. Expected: G3 and G5 red.
  - M2′ is optional (expected: G2 and G4 red).

  **Gate**: each mutant turns exactly its named tests red, and `git status` is clean afterwards. A mutant that turns nothing red
  means a guard is too weak: stop and report it. Depends on T004.

## Phase 4: Verify (phase 5, `/verify`)

- [x] **T006** [P] [US1] **The develop half.** On `origin/develop` (`a022312c`, or the parent of commit 1) in a throwaway worktree,
  run plan §Verification steps 1-7.
  - Record the state log around the restart, the two audit counts and the authorize status during the window.
  - **Expected (the defect)**: Degraded within one or two sweeps of T_restart, Offline again at about T_restart + 5:00-5:02, N0 + 2
    audit rows (`Offline → Degraded`, then `Degraded → Offline`), and authorize 200 in the window.
  - If develop does **not** show the flip, stop: the premise is wrong, and the fix must not be argued from the unit tests alone.
  - Run one Aspire stack at a time (`docker ps` first; take the lane's stack lock), and stop the stack afterwards.
  - Can start as soon as T001 is done.
- [x] **T007** [US1] **The fix half.** On the branch at commit 3, run plan §Verification steps 1-7 again.
  - **Gate**:
    - D is `Offline` on every 2-second sample from T_restart to T_restart + 5 min 30 s.
    - The audit count is unchanged (N0) for D.
    - The authorize trace answers 403 during the window.
    - The control camera H, if used, is `Healthy` throughout.
  - Write the verification note (`.claude/commands/verify.md`) quoting both runs side by side. §IV: `N/A — control-plane health
    watcher`. Not covered: a Degraded stream across a restart (spec *Out of scope*, row 1), and what MediaMTX delivers after admitting
    a session (spec A2).
  - Depends on T004 and T006 (one stack at a time).

## Phase 5: Review and PR (orchestrator)

- [ ] **T008** [US1] Run `backend-reviewer` and `/code-review` on the diff.
  - `/security-review` is not required: no trust-boundary code changes. The WHEP hook only reads a state that is now truthful for
    longer.
  - **Gate**: every finding is fixed, or refused in writing in the PR body. A fix that touches a G test's assertions is not allowed
    (block instead). Depends on T005 and T007.
- [ ] **T009** [US1] Open the PR with `gh pr create --base develop`. The body carries:
  - `Closes #3321`;
  - the T002 green output, the T003 red output (verbatim), the T005 counterfactual table, and the T006/T007 verification note;
  - `§IV: N/A — control-plane health watcher; no leg's per-frame or per-event path changes`;
  - spec *Out of scope* rows 1 and 2 as candidate follow-up issues for a human to file or decline.

  Park the PR per the lane rules (ADR-0144). Depends on T008.

## Dependencies

```
T001 ─► T002 ─► T003 ─► T004 ─► T005 ─┐
  │                       └─► T007 ───┼─► T008 ─► T009
  └─► T006 [P] (stack only) ─► T007 ──┘
```

- T002 and T003 own the same new file, so one owner works through them in order.
- T004 owns the one production file.
- T006 owns no file. It needs the Aspire stack, which T002-T005 do not use, so it is the one piece of real parallelism in this slice.
- T007 must follow T006 because both need the stack, and only one stack may run at a time.
