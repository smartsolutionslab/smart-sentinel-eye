# Tasks: A cancellation that is not ours must not stop the ingest loop

**Spec**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Issue**: #3299. No per-task issues.

**Board**: the lane picked #3299 from Project #13 (Todo, `agent:ready`), and that pick presupposes it is on the board. This agent's `gh`
token has no `read:project` scope, so `projectItems` reads back empty and could not confirm it. The orchestrator holds the card.

**Engineer**: backend. Scope is `src/EventIngestion/Infrastructure/Ingress/PersistenceLoopHostedService.cs` and
`tests/EventIngestion.Infrastructure.Tests` only. **No** `Log.cs`, DI module, contract, AppHost or migration change, which leaves no
overlap with #3294.

**Phase 4a colour: red (behaviour-changing).** T003's four tests must be observed failing on the unfixed code **by assertion** (not by a
build error), and their output quoted verbatim in the PR. A T003 test that arrives green is a phase-4 failure: stop and report, do not
adjust it. T004 is a guard expected green before and after.

**Never touched**: the assertions of every existing test in `PersistenceLoopHostedServiceTests.cs` (they must pass **unmodified**;
extending the nested fakes and adding `partial` are mechanical), `EventRepositorySaveCharacterisationTests`, `MqttConnectionLoopTests`,
and `MqttConnectionLoop.cs`.

**§IV: leg touched: Event → overlay state.** No hot-path change; no figure re-measured.

Format: `[ID] [P?] [Story] Description`. There is one story, and the tasks are strictly sequential. Red-first ordering forbids running the
fix alongside the tests, and every test task touches the same test class. Nothing is `[P]`. Nothing is foundational: no Shared.Kernel,
Shared.Contracts or AppHost work.

## Phase 1: Baseline

- [ ] **T001** [US1] On the branch with a clean tree, run `dotnet test tests/EventIngestion.Infrastructure.Tests -c Release` and record
      the pass count for `PersistenceLoopHostedServiceTests`. If anything is already red, stop and report it.

## Phase 2: Red first (test-writer)

- [ ] **T002** [US1] In `tests/EventIngestion.Infrastructure.Tests/PersistenceLoopHostedServiceTests.cs`, make the class `partial` and
      extend the nested fakes as plan §Tests "Fake extensions" describes:
      - `RecordingCompletion`: a given exception, or a wait-until-stopped, in `StoredAsync`;
      - `ScriptedEventRepository`: an ordered exception script;
      - `RecordingDeadLetterRepository`: a save-failure script and a saved count;
      - `Harness`: the loop's `ExecuteTask` state when the condition was met, and an injectable logger.

      Add a generic logger wrapper beside `Fakes/RecordingLogger.cs` if one is needed. Change no existing assertion. Re-run T001's filter:
      the same pass count, all green. Depends on T001.
- [ ] **T003** [US1] In the new `PersistenceLoopHostedServiceTests.TokenlessCancellation.cs`, add tests 1-4 from plan §Tests (red):
      - `An_acknowledgement_cancelled_by_no_token_of_ours_does_not_take_the_loop_down`
      - `A_batch_store_cancelled_by_no_token_of_ours_falls_back_to_storing_one_at_a_time`
      - `A_single_store_cancelled_by_no_token_of_ours_is_retried_like_any_transient_failure`
      - `A_dead_letter_write_cancelled_by_no_token_of_ours_keeps_the_delivery_until_it_is_recorded`

      Each throws a bare `new OperationCanceledException()` while the stopping token is live. Use a harness timeout of about 5 s, so a red
      run is not 40 s of waiting. Run them, and capture the **verbatim red output**: each must fail on its Shouldly assertion for the
      reason the plan's table gives. Depends on T002.
- [ ] **T004** [US1] In the same file, add the guard
      `Stopping_the_service_mid_acknowledgement_still_ends_the_loop_as_a_shutdown` (plan §Tests, test 5). Run it; it is expected
      **green** on unfixed code. Record that. If it is red, stop and report: the premise that shutdown works today would be wrong. Depends on
      T003.

## Phase 3: Fix (backend-engineer; receives T003's output as its brief, and may not edit T002-T004)

- [ ] **T005** [US1] In `PersistenceLoopHostedService.cs`:
      - add `private static bool IsShutdown(Exception exception, CancellationToken cancellationToken)`, the same body as
        `MqttConnectionLoop.cs:208-209`, beside `IsMissingPartition`, with one short why-comment and no spec, task or issue numbers;
      - change the filters at `:275`, `:320`, `:371` and `:410` to `when (!IsShutdown(ex, cancellationToken))`;
      - leave `:100` unchanged.

      Nothing else changes. Depends on T004.
- [ ] **T006** [US1] Run `EventIngestion.Infrastructure.Tests` in Release. T003 and T004 must be green, and every pre-existing test green
      and unmodified. Then run the counterfactual: restore `ex is not OperationCanceledException` at `:275` alone, confirm
      `An_acknowledgement_cancelled_by_no_token_of_ours_does_not_take_the_loop_down` goes red, revert, and re-run green. Record both outputs
      for the PR. Depends on T005.
- [ ] **T007** [US1] Run `dotnet build -c Release` (stop the Aspire stack first, or MSB3027 masquerades as a broken build), then
      `dotnet format --verify-no-changes` on the two touched projects. Both must be clean. Each commit must build on its own, and never
      use `--no-verify`. Depends on T006.

## Phase 4: Verify

- [ ] **T008** [US1] Write the phase-5 verification note (plan §Verification), including the §IV line. The live `docker pause` observation
      is best effort and not a gate; if run, record what the structured logs showed. After the PR's CI run, record the Docker integration
      job's result for `RestartLosesNothingIntegrationTests` and `MqttResubscribeAfterBrokerOutageIntegrationTests` with the run id
      (SC-003). Depends on T007 and the PR.

## Dependencies

T001 → T002 → T003 → T004 → T005 → T006 → T007 → (PR) → T008. There is no fan-out.

## Noted, not in this issue

The same filter appears at four other sites, none of which can stop a running host (spec §Out of scope):
- `MosquittoConnectionFactory.cs:51` can fail the host **at start**. It is masked today, and it warrants its own issue.
- `MqttSubscriberHostedService.cs:338` loses a log line.
- `Api/EventIngestStore.cs:74` answers 500 instead of 503.
- `Persistence/EventRepository.cs:100` has no consequence after this fix.
