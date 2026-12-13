# Implementation Plan: A failed retention pass must not stop the audit service

**Spec**: [spec.md](./spec.md) | **Tasks**: [tasks.md](./tasks.md) | **Issue**: #3305 | **Lane**: autonomous (ADR-0144)

## Summary

`AuditRetentionHostedService.ExecuteAsync` lets every non-OCE exception escape, so a transient database error while listing chunks
faults the worker and `StopHost` stops the audit process. It also swallows every OCE, so a token-less cancellation ends the worker
silently. The fix wraps each pass in a private `RunOnceSafelyAsync` that logs any failure except our own shutdown and carries on. The
two existing OCE catches get #3299's filter.

## Constitution and ADR check

| Rule | Status |
|---|---|
| §IV latency budget | N/A: the worker is off the event-to-overlay path. |
| §III bounded contexts | One context, two production files in its Application layer. No `Shared.Contracts` change, no cross-context reference. |
| ADR-0101 archive-then-drop | Order unchanged. No path added to `DropChunkAsync` (spec, *half-done pass*). |
| ADR-0185 outbox durability | Unchanged. `AuditChunkArchivedV1` is not a declared durable type, so it is sent inline and is **not** at-least-once. It can be lost at the commit's send and duplicated when the drop fails. Both are pre-existing, recorded in the spec, and sent to a follow-up issue. |
| ADR-0050 logging | One new `[LoggerMessage]` in `Application/Log.cs`. |
| ADR-0105 guards | No new public parameters; nothing to guard. |
| CLAUDE.md "no swallowed exceptions" | The catch-all logs at Error with the exception. That is the same shape as the per-chunk catch already in this file and the three precedents. |
| ADR-0139 / §Testing | Behaviour-changing: **red**. |
| ADR-0141 `Option<T>` | No signature change. |
| New ADR needed? | **No.** |

## Where the change lives

**`src/AuditObservability/Application/Retention/AuditRetentionHostedService.cs`**

1. `ExecuteAsync` calls `RunOnceSafelyAsync` for the startup pass and for each tick, in place of `RunOnceAsync`. Its outer catch becomes
   `catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)`.
2. Add a private `RunOnceSafelyAsync(CancellationToken)` in the two-catch form of `RevokedClientRefresher.cs:96-115`, the one sibling
   that already follows the rule and builds analyzer-clean:

   ```csharp
   try
   {
       await RunOnceAsync(cancellationToken);
   }
   catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
   {
       throw;
   }
   catch (Exception exception)
   {
       logger.RetentionSweepFailed(exception);
   }
   ```

   Give it one or two lines of why above it: `StopHost` would turn one failed pass into a stopped audit service, and the chunks stay in
   place for the next tick. No spec or issue numbers in the source.
3. In `ArchiveAndDropAsync`, add `when (cancellationToken.IsCancellationRequested)` to `catch (OperationCanceledException cancelled)`
   (`:164`). A token-less OCE then falls through to the existing `catch (Exception ex)`, which marks the journey, logs
   `ArchiveChunkFailed` and moves on. Trim that catch's comment (`:166-170`) to the why that is still true: only our own cancellation
   leaves the sweep, and the journey is marked first.
4. `RunOnceAsync` stays public and keeps its signature. The integration tests and the existing unit tests drive it.

**`src/AuditObservability/Application/Log.cs`**: add
`RetentionSweepFailed(this ILogger logger, Exception exception)` at **Error**, with the message *"Retention sweep failed; the worker keeps running and retries
on the next tick."* This is the text as built in 202bcdec. R1 pins its start (8f9b2fdd).

Error rather than Warning, which is what the two janitorial precedents use: if the same outage hit a single chunk it would log
`ArchiveChunkFailed` at Error, and a blip at the listing should not read as less severe than a blip at the drop. Retention is a
compliance obligation (spec 009 FR-013), not housekeeping.

### Share it from ServiceDefaults, or copy it? Copy, with the corrected filter.

- **No layer-correct home.** `AuditObservability.Application` references Domain, Shared.Kernel, Shared.CQRS and Shared.Contracts, not
  ServiceDefaults. Only the nine Infrastructure projects reference ServiceDefaults, which pulls in ASP.NET Core and OpenTelemetry.
  Shared.Kernel has no package references and holds value-object and `Result` base types. Making the helper reachable would mean a new
  layer dependency, which is a bigger change than the bug.
- **One caller would be speculative generality** (ADR-0036). Moving the two existing copies onto a shared helper *changes their
  behaviour*, because both filters are wrong by #3299's rule (spec, *Out of scope*). That is two more bug fixes, one of them in Identity,
  and each needs its own red test.
- **What is shared is the rule, not the code.** The helper is one try with two catches. The part that matters is the filter, and #3299
  settles it. Once the two siblings are fixed, consolidating three correct copies is a refactor worth its own issue. Consolidating now
  would mean copying a wrong filter into a shared place.

**Rejected alternatives**

- *Set `BackgroundServiceExceptionBehavior.Ignore` on the audit host.* That would hide every future worker fault in this process,
  including real defects, and the worker would still be dead after the fault. It is a host-wide policy change for a one-worker bug.
- *Move the listing inside a per-chunk-style try in `RunOnceAsync`.* Covers the listing but not the per-chunk scope resolution
  (`:102-107`) or the token-less OCE. The wrapper covers all of them in one place.
- *Retry the pass with backoff inside the tick.* That is a new behaviour spec 009 described and never built. Out of scope (spec).

## Tests

All tests go in a new file, `tests/AuditObservability.Application.Tests/Retention/AuditRetentionFailedPassTests.cs`, so that the
existing 343-line file does not grow past the advisory limit further and its assertions stay untouched. The host-level tests build
`Host.CreateEmptyApplicationBuilder(new())`: no default configuration sources, so no file watchers (see `a5df7adc`). They register the
worker with `AddHostedService` and fakes, set `AuditRetentionOptions.TickInterval` to about 20 ms, and use `TimeProvider.System`. Each wait
is a condition against a wall-clock deadline of about 5 s (ADR-0150), never a sleep. A failing fake **fails asynchronously**
(`await Task.Yield()` before throwing), so the red is an assertion and not an exception out of `StartAsync`.

New fakes (ADR-0054, hand-written, copied rather than shared because test projects do not reference each other):

- `Fakes/CapturingLogger.cs`: a copy of `tests/CameraCatalog.Application.Tests/Fakes/CapturingLogger.cs`, recording level, message and
  exception.
- `FakeAuditChunkInventory`, in the existing `Fakes/FakeAuditChunkArchiver.cs`: add `ListingAttempts`, `FailNextListing` (an `Exception?`,
  mirroring the archiver's `FailNextCall`), and a "block until cancelled" mode for the shutdown guard. Existing members unchanged.
- A test-local `TransientDatabaseFailure : DbException`, the base type of `NpgsqlException`.

| # | Test (sentence-style, ADR-0053) | Kind | Setup → assertion | Expected on `develop` |
|---|---|---|---|---|
| R1 | `A_database_error_while_listing_chunks_does_not_stop_the_host_and_the_next_tick_archives` | host | First listing throws `TransientDatabaseFailure`; one stale chunk. Wait until `ListingAttempts >= 2` **or** `ApplicationStopping` fires. Assert `ApplicationStopping.IsCancellationRequested` is false, then: second listing ran, the chunk was archived, announced and dropped, and exactly one Error entry carries the thrown exception. | **Red**: `ApplicationStopping.IsCancellationRequested should be False but was True` (`StopHost`). |
| R2 | `An_operation_cancelled_by_something_other_than_shutdown_does_not_end_the_worker` | host | First listing throws `new OperationCanceledException()` (no token). Wait until `ListingAttempts >= 2` **or** `worker.ExecuteTask.IsCompleted`. Assert `ExecuteTask.IsCompleted` is false, the second listing ran, and the failure was logged at Error. | **Red**: `ExecuteTask.IsCompleted should be False but was True`. The outer catch swallowed it and the worker returned. |
| R3 | `A_chunk_cancelled_by_something_other_than_shutdown_is_left_in_place_and_the_sweep_moves_on` | direct `RunOnceAsync(CancellationToken.None)` | Two stale chunks; the archiver's `FailNextCall = new OperationCanceledException()`. `Record.ExceptionAsync` is null; `Dropped` is only chunk 2; one `AuditChunkArchivedV1`; `journeys.Failure` is the OCE. | **Red**: `thrown should be null but was System.OperationCanceledException`. |
| G1 | `Stopping_the_host_during_a_pass_ends_the_worker_without_logging_a_failure` | host | Listing blocks until its token is cancelled. Wait for `ListingAttempts >= 1`; `host.StopAsync()`. No exception, no Error entry, `ExecuteTask` not faulted. | **Green** before and after. It catches an over-broad fix, such as a catch-all with no filter logging shutdown as a failure. |
| G2 | `A_chunk_cancelled_by_shutdown_marks_its_journey_and_leaves_the_pass` | direct | A cancelled CTS; archiver throws `new OperationCanceledException(cts.Token)`. `Should.ThrowAsync<OperationCanceledException>`; `journeys.Failure` is it; nothing dropped. | **Green** before and after. It catches an inverted or missing filter at `:164`. |

R1 also covers the startup pass, because the first pass *is* the startup pass. A tick pass takes the identical call.

**Counterfactual (SC-002)**: after green, delete the `when (...)` from the wrapper's OCE catch, which gives the verbatim
`IdempotencyReservationSweep` shape. R2 must go red again. Revert. Record both outputs for the PR.

**Adversary tests (added after phase 4a, commit `ef9a7ab8`).** The five tests above stay green under three plausible wrong fixes:
guarding only the startup pass, filtering on the *exception's* token instead of ours, and skipping the log while stopping.
`AuditRetentionAdversarialTests.cs` pins each of those, with eight tests (19 cases) over the `Fakes/ScriptedRetention.cs` fake. On
`28ef8d89`, 14 are red and 5 are green guards (T5 and the theory's four `DatabaseError` rows). All 19 pass under the fix as planned, so the plan does not change. tasks.md lists them as must-stay-unmodified.
The 12-row theory asserts the drop happens only after an archive and a released announcement. It does not assert that the announcement
is delivered (spec, *half-done pass*).

**No integration test, on purpose.** The change is control flow only, with no SQL or I/O shape change. In the Aspire fixture the worker runs
out of process with no fault-injection seam (`DropChunkIdentityIntegrationTests.cs:17-22` records exactly this), and its Postgres is
shared by the whole collection. R1 exercises the real `Microsoft.Extensions.Hosting` `StopHost` machinery, which is what the issue's
claim rests on. `NeutralFabRetentionRowIntegrationTests` and `DropChunkIdentityIntegrationTests` cover the success path and stay green
unmodified in CI.

## Verification (phase 5)

- `dotnet test tests/AuditObservability.Application.Tests`: all green. The output names R1-R3, G1-G2 and the adversary's T1-T8
  (19 cases).
  `dotnet build -c Release` is clean, and `dotnet format --verify-no-changes` passes on the touched projects.
- **End to end (optional; /verify decides)**: the procedure has a clean before and after.
  1. Locally, and not committed, set `AuditObservability:Retention:TickInterval` to `00:01:00` in the audit API's
     `appsettings.Development.json`.
  2. Run the AppHost and wait for the startup pass.
  3. `docker pause` the Postgres container across one tick. The audit resource must stay **Running** and log *"Retention sweep failed; the worker keeps running and retries on the next tick."*. On `develop` the same steps stop it, with the host's *"BackgroundService failed"* and `StopHost` lines.
  4. `docker unpause`. The next tick logs *"Retention sweep at …"*.

  Caveat: Wolverine's own agents see the same outage and will log about it. The evidence is the resource state and our two lines.

## Risks

- **Azure.Core and `HttpClient` timeouts as token-less OCEs** (spec premise 5) are from reading, not observed. If they never occur, R3's
  change is still correct by #3299's rule; it just guards a path that is rarer than stated.
- **A failed pass every day.** For example, a persistent misconfiguration would now log Error daily instead of stopping the process.
  That is louder per occurrence and quieter overall. The Error line is the signal, and an operator alert on it belongs to the
  production sink that ADR-0118 defers.
- **Accepted and out of scope** (spec, *Out of scope*): a failed startup pass now waits a full `TickInterval`, and a throwing logger in
  the catch-all would still reach `StopHost`.
- **Sent to follow-up issues filed by the lane coordinator**: the announcement's delivery under ADR-0185, unvalidated retention
  options, and late rows dropped unarchived.
