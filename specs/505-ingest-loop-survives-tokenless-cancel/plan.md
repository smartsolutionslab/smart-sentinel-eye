# Implementation Plan: A cancellation that is not ours must not stop the ingest loop

**Spec**: [spec.md](./spec.md) | **Tasks**: [tasks.md](./tasks.md) | **Issue**: #3299 | **Lane**: autonomous (ADR-0144)

## Summary

`PersistenceLoopHostedService` decides "is this a shutdown?" from the exception's type at four inner sites (`:275`, `:320`, `:371`,
`:410`), but from the stopping token at its outer catch (`:100`). An `OperationCanceledException` that belongs to no token of ours
(MQTTnet 5 raises a bare one when keep-alive aborts a blocked PUBACK write) therefore passes every inner filter, misses the outer one,
and escapes `ExecuteAsync`. The host then stops the process (`StopHost`).

**Fix**: the four inner filters ask the same question as the outer one, using the predicate `MqttConnectionLoop.IsShutdown` already
uses. A foreign cancellation then takes whatever ending its site gives any other failure. The four sites, the outer catch, the endings, the
backoff and the log lines are all unchanged.

## Constitution and ADR check

| Rule | Status |
|---|---|
| §IV latency budget | Leg *Event → overlay state*. Happy path unchanged: filters run only on a throw. On failure, it replaces "the process stops" with the existing per-site recovery. No figure re-measured. |
| §III bounded contexts / `Shared.Contracts` | EventIngestion only, Infrastructure layer only. No contract, no cross-context reference. |
| §II value objects (ADR-0139/0140) | No domain model touched; `PrimitiveBoundaryTests` unaffected. |
| §VI Aspire composition root | No resource or wiring change. |
| §VII observability | The existing `[LoggerMessage]` lines (ADR-0050) carry the exception at each site, so a foreign cancellation is logged where it is handled. Before the fix it was logged only by the host, as `BackgroundServiceFaulted`. |
| ADR-0175 (channel blocks) | Unchanged. That ADR names a keep-alive trip as an accepted cost of blocking. This fix makes the trip survivable at the acknowledgement. |
| ADR-0096 (MQTTnet 5, hand-rolled reconnect) | Unchanged. The reconnect loop already uses the token-bound rule. |
| ADR-0036 (smallest change) | One production file, four filter expressions, one private predicate. |
| ADR-0105 (`Ensure.That`) | No new argument guard. |
| ADR-0139 / constitution §Testing | Behaviour-changing: **red first**. |
| ADR-0141 (`Option<T>`, NRT) | No new parameter or nullable. |
| New ADR needed? | **No.** The rule was decided for `MqttConnectionLoop` (commit `b91feb87`); this applies it to the sibling loop. |

## Where the change lives

**Bounded context / layer**: EventIngestion, `Infrastructure/Ingress`. Domain, Application, Api and `Shared.Contracts` are untouched. No
entity, value object, invariant, domain event or integration event is added or changed. The domain → integration event path (handler →
`EventRepository.SaveAsync` → domain-event dispatch → Wolverine outbox) is the same code the loop already calls.

**One production file**: `src/EventIngestion/Infrastructure/Ingress/PersistenceLoopHostedService.cs`.

1. Add a private static predicate beside `IsMissingPartition`, identical in shape to `MqttConnectionLoop.cs:208-209`:

   ```csharp
   private static bool IsShutdown(Exception exception, CancellationToken cancellationToken) =>
       exception is OperationCanceledException && cancellationToken.IsCancellationRequested;
   ```

   It takes one short why-comment, saying that the type alone does not say whose cancellation it is because MQTTnet raises a bare one for an
   aborted socket write. It may point at `MqttConnectionLoop.IsShutdown`. No spec, task or issue numbers in source (CLAUDE.md, comments
   rule).
2. Change the four filters from `when (ex is not OperationCanceledException)` to `when (!IsShutdown(ex, cancellationToken))` at `:275`,
   `:320`, `:371` and `:410`. In every one of them `cancellationToken` is the stopping token passed down from `ExecuteAsync` through
   `RunCycleAsync`.
3. `:100` stays as it is; it is already the token-bound outer form. `Log.cs`, `EventIngestionInfrastructureModule.cs` and
   `PersistenceLoopHostedService.Ending.cs` are **not touched**, so there is no overlap with #3294.

### What happens to the in-flight batch, per site (no loss, no duplicate row)

| Site | Ending after the fix | Why nothing is lost or doubled |
|---|---|---|
| `:275` acknowledgement (`StoredAsync` / `AbandonedAsync`) | `AcknowledgementFailed` warning; the loop moves on to the next delivery in the batch. | The delivery is already stored (or recorded). The broker's persistent session keeps the unacknowledged copy and redelivers it after `MqttConnectionLoop` reconnects. The redelivery ends `EventAlreadyIngested` → *Stored* → acknowledged (spec 020 FR-003). |
| `:320` dead-letter write | `IngestAbandonFailed`; returns `false`; the delivery is carried, unacknowledged. | It is released only once a later cycle has recorded it (spec 020 FR-008). |
| `:371` batch store | `BatchFellBackToSingles`; the same deliveries are stored one at a time in the same cycle. | Nothing was committed: `EventRepository.SaveAsync` commits last. If a cancellation landed after the commit, the singles find `EventAlreadyIngested` and end *Stored*. |
| `:410` single store | `IngestDispatchFaulted`; `NoteFailure`; ends *Failed*; carried and retried after the backoff, inside the retry window. | It is unacknowledged until it stores. Past the window it is dead-lettered, as any persistent failure is (spec 020 FR-005/FR-007). |
| any site, stopping token cancelled | The exception propagates to `:100`, which logs `PersistenceLoopStopping` and returns. | Whatever is in flight is unacknowledged, so the broker redelivers it after the restart. This is today's shutdown path, unchanged. |

### Rejected alternatives

- **One catch around `RunCycleAsync` that treats a foreign OCE as a failed cycle.** This would lose in-flight state. `RunCycleAsync`
  empties `carried` into a local at its start, so a throw mid-cycle drops every unfinished delivery from memory. The broker would still hold
  them, but un-acknowledged and never retried, which fills its in-flight window until a reconnect. Per-site handling keeps each delivery's
  ending.
- **Extract `IsShutdown` into one shared helper for both loops.** This changes `MqttConnectionLoop`, which is a refactor mixed into a fix
  (CLAUDE.md, ADR-0036), for two one-line copies in one namespace. Revisit if a third caller appears.
- **Compare `exception.CancellationToken` with our token.** EF Core and Npgsql can surface our own cancellation with a linked token or
  none, so equality would misread a genuine shutdown as a failure. The stopping token's state is the reliable signal, and it is what
  `MqttConnectionLoop` uses.
- **Set `BackgroundServiceExceptionBehavior.Ignore`.** This is a host-wide policy change, so it would need an ADR. It would also leave a
  dead loop in a live process: ingesting nothing while `/health` stays green, because health cannot return unhealthy (ADR-0154, #2125).
  That is worse than a restart.

## Tests

All tests go in `tests/EventIngestion.Infrastructure.Tests`. They drive the **real** loop with the real `IngestEventCommandHandler` and
`IngestEventBatchCommandHandler` over the existing in-memory fakes, the same harness as
`An_acknowledgement_that_throws_does_not_take_the_loop_down` (`PersistenceLoopHostedServiceTests.cs:407`). Hand-written fakes only
(ADR-0052, ADR-0054). Names are sentence-style (ADR-0053).

**Placement.** Make `PersistenceLoopHostedServiceTests` `partial`, put the new tests in
`PersistenceLoopHostedServiceTests.TokenlessCancellation.cs`, and extend the nested fakes where they live. These are mechanical changes:
**no existing test's assertions change**.

**Fake extensions (test-only, backwards compatible)**:
- `RecordingCompletion`: optionally throws a given exception from `StoredAsync`, after counting the call. Optionally awaits
  `Task.Delay(Timeout.Infinite, cancellationToken)` until stopped. `ThrowOnStored` keeps its current meaning.
- `ScriptedEventRepository`: an ordered script of exceptions thrown by successive `SaveAsync` calls before it succeeds. `FailuresBeforeSuccess`
  and `PoisonPayload` keep their current meaning.
- `RecordingDeadLetterRepository`: the same per-`SaveAsync` failure script, plus a count of letters actually **saved**. `Captured`
  records on `Add`, so a failed save would otherwise be counted.
- `Harness`: exposes whether the loop's `ExecuteTask` had completed when the condition was met, and accepts an
  `ILogger<PersistenceLoopHostedService>`. `Fakes/RecordingLogger.cs` is non-generic, so it needs a generic wrapper.

**Red (new behaviour; each must fail on `397f8ad2` by assertion, not by a build error)**:

| # | Test | Setup | Asserts | Expected red reason |
|---|---|---|---|---|
| 1 | `An_acknowledgement_cancelled_by_no_token_of_ours_does_not_take_the_loop_down` | Deliveries A and B. A's `StoredAsync` throws `new OperationCanceledException()`. | `b.Stored == 1`; the loop's `ExecuteTask` was not completed when the condition was met. | `b.Stored` is `0`: A's OCE passes `:275`, misses `:100`, and `ExecuteTask` ends *Canceled* after the first acknowledgement. The wait runs to the harness timeout. |
| 2 | `A_batch_store_cancelled_by_no_token_of_ours_falls_back_to_storing_one_at_a_time` | One delivery. Repository script `[OCE]`, then success. | `Stored == 1`, `Attempts == 2`. | `Stored` is `0` and `Attempts` is `1`: the OCE escapes at `:371` before the fallback. |
| 3 | `A_single_store_cancelled_by_no_token_of_ours_is_retried_like_any_transient_failure` | One delivery. Script `[InvalidOperationException, OCE]`, then success. `Window` set long (for example 1 min), so abandonment cannot satisfy the test (see the harness note at `:512-527`). | `Stored == 1`, `Abandoned == 0`, `Attempts == 3`. | `Stored` is `0` and `Attempts` is `2`: the batch falls back, then the single's OCE escapes at `:410`. |
| 4 | `A_dead_letter_write_cancelled_by_no_token_of_ours_keeps_the_delivery_until_it_is_recorded` | `DeclareStrictForMunichPlc`. Dead-letter save script `[OCE]`, then success. | `Abandoned == 1` (exactly once); one saved dead letter with `DeadLetterReason.Refused`. | `Abandoned` is `0`: the OCE escapes at `:320`. |

**Guard (FR-002; expected green before and after)**:

| # | Test | Setup | Asserts |
|---|---|---|---|
| 5 | `Stopping_the_service_mid_acknowledgement_still_ends_the_loop_as_a_shutdown` | One delivery whose `StoredAsync` waits on the stopping token. A recording logger. The harness stops the loop once `Stored == 1`. | `ExecuteTask.IsCompletedSuccessfully`. The `Information` line "Persistence loop stopping (cancellation)." is logged. **No** `Warning` "Could not acknowledge" is logged. `Stored == 1` (not retried). |

Test 5 pins the over-broad fix that catches every OCE. That fix would pass tests 1-4, log an acknowledgement failure on every shutdown,
and never log the stopping line. Test 5 is a guard, not red evidence. The PR quotes the red output of tests 1-4.

**Must stay unmodified**: every existing test in `PersistenceLoopHostedServiceTests.cs`, especially
`An_acknowledgement_that_throws_does_not_take_the_loop_down`. Also `EventRepositorySaveCharacterisationTests` and `MqttConnectionLoopTests`.

**For `test-adversary`** (the issue is a failure mode, so the orchestrator runs it), seams worth attacking:
- `TaskCanceledException` at each site;
- `new OperationCanceledException(new CancellationToken(true))`, a foreign *cancelled* token while ours is live, which must be a failure;
- a token-less OCE from `AbandonedAsync` (the rejected-ack branch of `:275`);
- a token-less OCE on every single store, which must be dead-lettered after the window and must not spin;
- a token-less OCE raised as stop begins, which must be a shutdown.

## Verification (phase 5)

- `dotnet test tests/EventIngestion.Infrastructure.Tests -c Release`: all green, and the tests above named in the note.
- **Counterfactual**: restore `ex is not OperationCanceledException` at `:275` alone, confirm test 1 goes red, then revert. Record both
  outputs in the PR.
- **Optional live observation (best effort, not a gate)**. Run the Aspire stack with the scenario simulator publishing. `docker pause`
  the mosquitto container for more than 45 s (1.5 × the 30 s keep-alive), then unpause. Confirm that `event-ingestion` stays *Running*
  with no `BackgroundServiceFaulted` in its structured logs, and that new events are stored after the reconnect. Whether the bare-OCE
  branch is actually hit depends on socket buffering, so a pass is evidence of survival, not of the branch.
- CI: the Docker integration job stays green for `RestartLosesNothingIntegrationTests` and
  `MqttResubscribeAfterBrokerOutageIntegrationTests` (SC-003).
- §IV: PR section reads "Event → overlay state: no hot-path change (exception filters only); failure path now recovers instead of stopping
  the process; no figure re-measured."

## Risks

- **The MQTTnet trigger is read, not observed** (spec premise 5). The fix does not depend on it: the tests pin the loop's contract for
  *any* foreign cancellation at each site.
- **Persistent foreign cancellation at the acknowledgement** after a disconnect logs one warning per delivery still in the channel.
  Today's code already does this for every non-OCE acknowledgement failure. Bounded by the channel (5,000, ADR-0175).
- **A rejected delivery whose acknowledgement fails can be dead-lettered twice on redelivery.** This already happens for every
  acknowledgement failure and is out of scope (spec, Edge cases).
