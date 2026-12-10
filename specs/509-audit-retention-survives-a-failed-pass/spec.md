# Feature Specification: A failed retention pass must not stop the audit service

**Feature Branch**: `fix/3305-audit-retention-survives-db-blip`

**Created**: 2026-12-10

**Status**: Ready for plan. No `[NEEDS CLARIFICATION]` markers remain.

**Issue**: #3305. **Lane**: autonomous (ADR-0144), `agent:ready`.

**Input**: "AuditObservability: a transient database error in the retention worker stops the audit service" (#3305).

**Governing decisions**: ADR-0101 (archive, then `drop_chunks`, never the reverse), ADR-0088 (Postgres outbox: the announcement is
at-least-once), ADR-0050 (`[LoggerMessage]` logging), ADR-0054 (hand-written fakes), ADR-0150 (tests wait for a condition), ADR-0139 and
ADR-0144 (red first). The cancellation rule is the one #3299 settled for EventIngestion, already applied in
`RevokedClientRefresher.cs:103`: **only an `OperationCanceledException` raised while our own stopping token is cancelled is shutdown.**
No new ADR is needed: three hosted services already guard against `StopHost` this way, and the fix applies an existing rule.

**Latency budget (§IV): N/A.** The retention worker is a daily background job in AuditObservability, on none of the six
event-to-overlay legs.

## The issue's premises, checked (`develop` at `397f8ad2`, by reading, nothing run)

| # | Claim in #3305 | Verdict | Evidence |
|---|---|---|---|
| 1 | The chunk listing sits outside the per-chunk try/catch | **True** | `AuditRetentionHostedService.cs:74-80` lists in its own scope; the only try/catch is in `ArchiveAndDropAsync` (`:132-180`). The per-chunk scope and its four `GetRequiredService` calls (`:102-107`) are outside it as well. |
| 2 | `ExecuteAsync` catches only `OperationCanceledException` | **True** | `:44-57`, the `catch (OperationCanceledException)` at `:54`, unfiltered. |
| 3 | A Postgres blip at the daily tick faults the worker, and .NET's default `StopHost` stops the service | **True** | Any non-OCE exception from the listing escapes `RunOnceAsync`, then `ExecuteAsync`, and `ExecuteTask` faults. `HostOptions.BackgroundServiceExceptionBehavior` defaults to `StopHost` and nothing in `src` sets it. The **startup** pass (`:47`) is exposed the same way. The process that stops also runs the audit ingest listeners, so audit capture stops with it. Under k3s a restart re-runs the startup pass, so a longer outage becomes a crash loop. |
| 4 | Fix: copy `RunOnceSafelyAsync` from `IdempotencyReservationSweep.cs:70-94` | **Shape right, filter wrong** | The method is at `:82-96`. Its `catch (OperationCanceledException) { throw; }` (`:88`) and `ExecuteAsync`'s `catch (OperationCanceledException)` (`:66`) are both unfiltered. By #3299's rule a token-less OCE is not shutdown, yet there it ends the sweep silently: the host stays up and the sweep is dead until the next restart. A verbatim copy would bring that defect here. |
| 5 | *(found, not in the issue)* | **Same file, same rule** | A token-less OCE from one chunk is rethrown at `:164-173`. It escapes `RunOnceAsync` and `:54` swallows it, so `ExecuteAsync` returns and retention is over until the next restart, with nothing logged at Warning or above. Both Azure.Core's network timeout and `HttpClient.Timeout` surface as a `TaskCanceledException` not tied to the caller's token (from reading, not observed). |

## User Scenarios & Testing

### User Story 1 — A failed retention pass costs one tick, never the service (Priority: P1)

The audit service keeps running and keeps capturing audit events when one retention pass fails, for any reason other than its own
shutdown. Chunks the failed pass did not finish stay in the hot tier, and the next tick retries them.

**Why this priority**: it is the whole defect. One story, one slice.

**Independent test**: new unit tests in `AuditObservability.Application.Tests` run the worker inside a real generic host (no Aspire, no
Docker), with fakes for the inventory, archiver, bus and commit. They are red on `develop`, green after the fix, and the existing retention
tests pass unmodified. Phase 5 can also observe it end to end (procedure in `plan.md`, *Verification*).

**Acceptance scenarios**

```gherkin
Scenario: a database error while listing chunks (the issue)
  Given the audit service is running its retention worker
  And the chunk listing throws a database exception on the next pass
  When that pass runs
  Then the host keeps running and the worker keeps ticking
  And the failure is logged at Error with the exception
  And nothing is archived, announced or dropped in that pass
  And the next tick lists again, then archives, announces and drops every chunk past the boundary

Scenario: a cancellation that is not shutdown ends nothing (conflict with the shutdown path)
  Given the retention worker is running and the host is not stopping
  When a pass throws an OperationCanceledException that no token of ours raised
  Then it is a failed pass: logged at Error, and the next tick runs

Scenario: one chunk's archive is cancelled by something other than shutdown
  Given two chunks past the boundary
  When the first chunk's archive throws an OperationCanceledException that our token did not raise
  Then the first chunk is left in place, its journey is marked failed and the chunk failure is logged
  And the second chunk is archived, announced and dropped in the same pass

Scenario: the host stops during a pass (must not regress)
  Given a pass is waiting on the database
  When the host stops
  Then the worker ends without an unhandled exception
  And no failed pass is logged

Scenario: our token is cancelled during one chunk's archive (must not regress)
  Given our token is cancelled while a chunk is being archived
  Then that chunk's journey is marked failed, the chunk is not dropped, and the cancellation leaves the pass
```

*Bad request*: N/A. The worker takes no request and has no input surface.
*Auth*: N/A. No endpoint, scope, token or fab resolution is touched.

### What a half-done pass leaves behind (ADR-0101's ordering)

Per chunk, in one scope: archive (idempotent upload) → publish `AuditChunkArchivedV1` → commit (release from the outbox) →
`drop_chunks`. The chunk identifier is derived from the Timescale chunk name (`TimescaleAuditChunkInventory.cs:96-110`), so the next pass
sees the same chunk under the same identifier.

| A pass fails... | Left behind | Next pass | Lost? | Duplicated? |
|---|---|---|---|---|
| while listing | nothing done | lists again | No | No |
| during the archive | chunk in the hot tier, no object (or a complete one) | archiver writes, or short-circuits with `AlreadyArchived` | No | No |
| after the archive, before or at the commit | chunk in the hot tier, object present, nothing released | `AlreadyArchived`, one announcement | No | No |
| after the commit, at the drop | chunk in the hot tier, object present, **announcement released** | `AlreadyArchived`, **a second announcement**, then the drop | No | **One extra `AuditChunkArchivedV1`, so one extra audit row** |

The fix adds no path to `DropChunkAsync`: the drop is still reached only after the archive and commit returned in the same `try`, so it
**cannot lose a chunk**. It changes only what happens *after* an exception has already escaped. The duplicate in the last row already
happens today for any drop failure, through the per-chunk catch. The fix neither creates that window nor widens it. A token-less OCE at
the drop now lands there instead of ending the worker. Accepted: ADR-0088's outbox is at-least-once, and the only consumer is this
context's own audit handler.

## Requirements

- **FR-001** A retention pass, the startup pass included, that throws anything other than an `OperationCanceledException` raised while the
  worker's stopping token is cancelled MUST be logged at **Error** with the exception, and MUST end neither the worker nor the host. The
  next tick runs on schedule.
- **FR-002** Only an `OperationCanceledException` with the worker's own token cancelled is shutdown (#3299). Both the new pass wrapper and
  `ExecuteAsync`'s outer catch apply that filter.
- **FR-003** In the per-chunk path, an `OperationCanceledException` raised while our token is **not** cancelled MUST be handled like any
  other chunk failure: the journey is marked failed, `ArchiveChunkFailed` is logged, the chunk is left in place, and the sweep moves on to
  the next chunk. With our token cancelled, behaviour is unchanged: the journey is marked failed and the exception is rethrown.
- **FR-004** The per-chunk order archive → publish → commit → drop, the scope per chunk, and the journey per chunk stay as they are.
- **FR-005** No change to `IAuditChunkInventory`, `IAuditChunkArchiver`, `AuditChunkArchivedV1`, the registration or
  `AuditRetentionOptions`. No retry or backoff inside a pass.
- **FR-006** Every new-behaviour test MUST be observed failing on the unfixed code, with its failure quoted in the PR (ADR-0139).
- **FR-007** The existing tests in `AuditRetentionHostedServiceTests.cs` and the retention integration tests pass **unmodified**.

## Success criteria

- **SC-001** The three red tests (plan, *Tests*) fail on `develop` for the stated reasons and pass after the fix. The two guards pass
  both before and after.
- **SC-002** Counterfactual: removing the filter from the new pass wrapper, which gives the verbatim `IdempotencyReservationSweep`
  shape, turns the token-less-OCE test red again.
- **SC-003** `dotnet build -c Release` is clean. The Application project's coverage stays at or above 80 % (ADR-0065).

## Out of scope (recorded, not fixed)

- **`IdempotencyReservationSweep.cs:66,88`** (ServiceDefaults, registered in 8 services): a token-less OCE ends the sweep silently.
  **`OrphanedClientSweepHostedService.cs:65`** (Identity): the inner OCE catch is unfiltered while the outer one (`:46`) is filtered, so a
  token-less OCE escapes `ExecuteAsync` and `StopHost` stops Identity. Each is the #3299 rule in another context, and each needs its own
  red test. They are candidates for follow-up issues.
- **AuditObservability siblings**: none. The context registers exactly one hosted service
  (`AuditObservabilityInfrastructureModule.cs:96`). The other hosted service in the audit process, `RevokedClientRefresher`
  (ServiceDefaults), already follows the rule (`:103`). Wolverine's own agents are third-party.
- **Retrying within the day.** A failed pass waits one `TickInterval` (24 h by default). Spec 009's "exponential backoff" for an archive
  outage was never built. Chunks waiting a day past 90 days is the storage overhead spec 009's risks section accepts.
- **The duplicate announcement** in the commit-then-drop window, which is unchanged by this spec.
- **Runbook**: `docs/runbooks/audit-observability.md` is being edited by #3298. Not touched here.
