# Feature Specification: An Offline stream stays Offline across a restart

**Feature Branch**: `fix/3321-offline-stays-offline-on-restart`

**Created**: 2026-12-14

**Status**: Ready for plan. No `[NEEDS CLARIFICATION]` markers remain. Assumptions are marked **[ASSUMPTION]**.

**Issue**: #3321. **Lane**: autonomous (ADR-0144), `agent:ready`.

**Input**: "StreamDistribution: after every restart, Offline streams are announced Degraded and then Offline again" (#3321).

**Governing decisions**:
- spec 002 FR-004, FR-008 and FR-009 are the authority for the stream state machine. The only edges are
  `Provisioning → Healthy → Degraded → Offline`, plus recovery to `Healthy` from Degraded or Offline. **There is no
  `Offline → Degraded` edge.** `StreamState.cs:9-15` lists the same edges.
- ADR-0153 and constitution §Availability: one instance per service. `StreamHealthWatcher`'s `degradedSince` clock is named
  there as per-instance state (ADR-0153 `:28`). A restart is a new instance, so the clock starts empty.
- ADR-0040 and ADR-0088: a domain event becomes `StreamHealthChangedV1` through the outbox. ADR-0161 and ADR-0171: the WHEP
  authorize hook.
- ADR-0036 (smallest change), ADR-0139 and ADR-0144 (red first, two colours, the lane), ADR-0052, ADR-0053 and ADR-0054 (test
  conventions), ADR-0103 (integration tests only on the Aspire fixture).

**No new ADR is needed.** Spec 002 already decides that an Offline stream leaves Offline only by recovering. This slice makes the
watcher obey that after a restart, as it already does while running.

**Latency budget (§IV): N/A.** The health watcher is control plane. It reads MediaMTX's path list on a 2 s timer and writes the
stream row. No frame and no fab event pass through it, and `StreamHealthChangedV1` has one consumer, audit, which is not the overlay
projection. Plan §IV gives the reasoning per leg.

## The issue's claims, checked (2026-12-14, `origin/develop` at `a022312c`)

The watcher, the aggregate, the handler and the WHEP handler are unchanged since the review commit `397f8ad2`.

| # | Claim in #3321 | Verdict | Evidence |
|---|---|---|---|
| 1 | `degradedSince` lives in memory | **True** | `StreamHealthWatcher.cs:43`, a field of a singleton hosted service (`StreamDistributionInfrastructureModule.cs:214`). Nothing persists or seeds it. ADR-0153 `:28` records it as per-instance state. |
| 2 | After a restart, a stream that is Offline and not ready gets `degradedSince = now`, returns `false`, and the handler reports Degraded | **True, for every non-retired Offline stream whose path is not ready on the first successful sweep** | `ShouldDeclareOffline`, `StreamHealthWatcher.cs:223-244`. A not-ready Offline stream skips `:225-229` (not ready) and `:231-235` (not Healthy or Provisioning), finds no entry at `:237`, sets one, and returns `false` at `:240`. The handler then takes its third branch, `ReportDegraded` (`ReportStreamHealthCommandHandler.cs:63-66`). `Stream.ReportDegraded` has no guard for Offline and raises `Offline → Degraded` because `previous != Degraded` (`Stream.cs:235-258`). A path missing from MediaMTX counts as not ready ("path not registered", `:146-148`). The one-tick absence hold cannot apply on the first sweep, because `pathsPresentInLastSweep` starts empty (`:45`). If the first batch read fails, that tick dispatches nothing (`:115-119`) and the flip happens on the first read that succeeds. |
| 3 | Then Degraded → Offline after the window | **True. The window is 5 minutes, a constant** | `OfflineAfter = TimeSpan.FromMinutes(5)` at `StreamHealthWatcher.cs:41`. It is `private static readonly`, with no options class and no configuration key. From the second sweep the stream reads as Degraded, the entry set at the first sweep is found, and `:243` returns `false` until `now - degradedAt >= 5 min`. Then `ReportOffline` raises `Degraded → Offline` (`Stream.cs:260-288`). With the 2 s poll (`:40`), Offline returns about 5:00 to 5:02 after the first post-restart sweep. |
| 4 | Each dead camera publishes and audits Offline→Degraded, then Degraded→Offline | **True. Two `StreamHealthChangedV1` and two audit rows per dead camera per restart** | Pending events are dispatched at save (`StreamRepository.cs:38-61`). `StreamHealthChangedDomainEventHandler.cs:42-60` begins a journey and publishes `StreamHealthChangedV1` through the outbox. The only consumer in `src` is AuditObservability (`IntegrationEventAuditHandler.cs:51`), which writes one `audit_events` row per delivery. Nothing else subscribes: no overlay, wall or notification consumer. |
| 5 | "Reported, not re-read": for those five minutes WHEP admits viewers to dead cameras | **True. The hook admits; it does not deliver media** | `AuthorizeWhepCommandHandler.cs:67` re-reads the stream on every authorize, and `:136-139` refuses only `State == Offline` (`WHEP_STREAM_UNAVAILABLE`, 403, `AuthorizeWhepErrors.cs:25-29`). A Degraded stream is admitted, so during the window the hook says yes to a camera that has no source. **[ASSUMPTION A2]** covers what MediaMTX does next. |
| 6 | (Observable, not in the issue) the UI | **Wall tiles leave "offline" and retry; the console badge turns from fault to warning** | `useWhepSession.ts:199` derives the offline message only for `'Offline'`. `:265-273` short-circuits an Offline tile to the `offline` status with no WHEP attempt. The effect depends on that message (`:438`), so a stream that turns Degraded re-runs it and opens a WHEP session. A failure that is not `forbidden` is retried with jittered backoff (`:82-84`, `:299`, `:425`). The tile's stream read polls every 5 s (`useCameraStream.ts:16`). The console's camera list polls every 5 s (`CamerasPage.tsx:24`) and renders `Degraded` as `warning` rather than `Offline` as `fault` (`StreamHealthBadge.tsx:9-14`). |
| 7 | The suggested fix: `if (currentState == StreamState.Offline) return true;` | **Right, if it is placed after the readiness check** | Plan §Design works through every case. In short: `ReportOffline` on an Offline stream raises nothing (`Stream.cs:277`, pinned by `StreamTests.cs:177`). Recovery is unaffected because readiness is checked first. Healthy, Degraded and Provisioning streams are unaffected because the branch matches Offline only. **Placed before the readiness check it would be wrong**: the handler gives a declared Offline precedence over a ready observation (`ReportStreamHealthCommandHandler.cs:55-62`, pinned by `ReportStreamHealthPrecedenceCharacterisationTests`), so a recovered camera would stay Offline and be refused by WHEP indefinitely. |

**Not in the issue**: the restart also restarts a *Degraded* stream's window. That stream is not flipped, so nothing is mis-announced,
but it reaches Offline up to 5 minutes later than it should. See *Out of scope*, row 1.

## User Scenarios & Testing

### User Story 1: A dead camera stays Offline when StreamDistribution restarts (Priority: P1)

A camera has been unreachable long enough that its stream is Offline. StreamDistribution restarts (a deploy, a crash, or a host
reboot). The stream stays Offline. Nothing is announced, nothing is audited, WHEP keeps refusing it, and the wall and the console keep
showing it as offline. If the camera comes back, the stream recovers to Healthy as it always did.

**Why this priority**: this is the whole defect. It is one story and one slice. Every restart today produces two false
announcements and two audit rows per dead camera, and opens a five-minute window in which the wall retries sessions for those cameras.
In a 250-camera fab, dead cameras are the ordinary case, not the exception.

**Independent test**: one new unit test class drives the real `StreamHealthWatcher.DispatchAsync`, the real
`ReportStreamHealthCommandHandler` and real `Stream` aggregates over a fake clock and an in-file repository. A "restart" is a new
watcher instance over the same stored streams, which is exactly what a process restart keeps and loses. The class asserts the command
the watcher dispatches, the state after every sweep, and every health change the save would have dispatched. Phase 5 repeats the
reported case on the Aspire stack, against `develop`.

**Acceptance scenarios**

```gherkin
Scenario: an Offline stream whose camera is still dead stays Offline across a restart (the reported case)
  Given a stream that is Offline because its camera has been unreachable for more than 5 minutes
  When StreamDistribution restarts
  And the camera's path is still not ready on every sweep for the next 5 minutes and more
  Then the stream is Offline after every sweep
  And no StreamHealthChangedV1 is published for it
  And no audit row is written for it

Scenario: WHEP keeps refusing an Offline stream after a restart (auth)
  Given a stream that is Offline before a restart and whose camera is still dead after it
  When a viewer holding sse.streams.read for the stream's fab opens a WHEP session within 5 minutes of the restart
  Then the authorize hook refuses it with WHEP_STREAM_UNAVAILABLE

Scenario: an Offline stream whose camera comes back after a restart recovers (conflict: must not regress)
  Given a stream that is Offline before a restart
  And its path is not ready on the first sweep after the restart
  When its path is ready on a later sweep
  Then the stream is Healthy
  And the last announcement for it is a change to Healthy

Scenario: a Healthy stream whose camera dies during a restart is Degraded, not Offline (conflict: must not regress)
  Given a stream that is Healthy before a restart
  When its path is not ready on the first sweep after the restart
  Then the stream is Degraded
  And it is announced as Healthy to Degraded

Scenario: a Degraded stream is not declared Offline early by a restart (conflict: must not regress)
  Given a stream that is Degraded before a restart
  When its path is not ready on the first sweep after the restart
  Then the stream is still Degraded and nothing is announced
  And it is declared Offline once a full window has passed since the restart

Scenario: a stream seen for the first time while Provisioning is Degraded, not Offline (conflict: must not regress)
  Given a newly provisioned stream that the watcher has never observed
  When its path is not ready
  Then the stream is Degraded
```

*Bad request*: N/A. There is no endpoint and no input. The closest analogue is a failed health read on the first sweep after a
restart. That dispatches nothing and is already covered (`StreamHealthWatcherScopeTests.A_failed_batch_call_skips_the_whole_tick_without_crashing_the_watcher`).

*Auth*: the WHEP scope and fab checks are unchanged (`AuthorizeWhepCommandHandler.cs:62-65`, `:130-134`). This slice only keeps
the state the hook reads truthful, so the refusal of an Offline stream (`:136-139`) holds through a restart.

### Edge cases

- **The first sweep after a restart fails to read MediaMTX.** Nothing is dispatched (`StreamHealthWatcher.cs:115-119`). The next
  successful sweep finds the stream Offline and keeps it Offline. Unchanged.
- **MediaMTX has also lost the path** ("path not registered", `:146-148`). It is not ready, so the stream stays Offline.
- **A stream is retired between the read and the dispatch.** `DispatchAsync` skips it at `:130-134`. If the handler still meets it,
  `ReportOffline` throws in `EnsureNotRetired` just as `ReportDegraded` did, and the handler returns `InvalidStateTransition`.
  Only the target named in that refusal changes, from Degraded to Offline (`ReportStreamHealthCommandHandler.cs:69-77`). The
  aggregate's half is covered by `RetireHealthRaceIntegrationTests`, which sends its command directly and is unaffected.
- **Restarts more often than every 5 minutes.** Today every dead camera flips Offline → Degraded at the first restart and never gets
  back to Offline, because each restart restarts the window. After the fix, Offline streams stay Offline. Degraded ones still never
  reach Offline (*Out of scope*, row 1).
- **Without a restart.** Unchanged. A running watcher already declares an Offline stream offline on every sweep, because its entry is
  older than the window. The fix gives the same answer without consulting the entry.

## Requirements

- **FR-001** On every sweep, an Offline stream whose path is not ready MUST be declared Offline, whether or not the watcher holds a
  window entry for it. So after a restart, an Offline stream MUST NOT be reported Degraded.
- **FR-002** An Offline stream whose path is ready MUST recover to Healthy exactly as today (spec 002 FR-009). Readiness MUST be
  decided before the Offline rule.
- **FR-003** Healthy, Provisioning and Degraded streams MUST behave exactly as today, with or without a restart. A not-ready Healthy or
  Provisioning stream is Degraded. A Degraded stream becomes Offline only after a full window from the start of the window the
  current watcher holds.
- **FR-004** The change MUST be confined to `StreamHealthWatcher.ShouldDeclareOffline`. It MUST NOT change the aggregate, the handler,
  a contract, a migration, a setting, a log message or the WHEP handler. The new branch carries at most a short *why* comment (CLAUDE.md
  comment rule).
- **FR-005** The new-behaviour tests MUST be observed failing on the unfixed code **by assertion**, and that output MUST be quoted in
  the PR (ADR-0139). The guard tests MUST be observed green on the unfixed code and MUST pass unmodified after the fix.

## Success criteria

- **SC-001** On `a022312c`, R1 and R2 (plan §Tests) fail for the reasons the plan gives, and G1-G5 pass. After the fix all seven pass,
  with G1-G5 unmodified.
- **SC-002** The counterfactuals in plan §Tests turn the named guard red: the Offline branch above the readiness check (M1), a missing
  window entry treated as expired (M2), and the shortcut widened to Degraded (M3).
- **SC-003** On the Aspire stack, an Offline stream stays Offline for at least 5 minutes 30 seconds after `stream-distribution`
  restarts, and no `StreamHealthChangedV1` audit row is written for its camera after the restart. On `develop` the same procedure
  shows Degraded within seconds of the restart, Offline again about 5 minutes later, and two audit rows.
- **SC-004** `dotnet build -c Release` is clean, and `StreamDistribution.Domain.Tests`, `.Application.Tests` and `.Infrastructure.Tests`
  are green.

## Assumptions

- **[ASSUMPTION A1]** "Restart" means the StreamDistribution process starting again, for any reason. A MediaMTX restart alone does not
  trigger the defect, because the watcher and its window survive it.
- **[ASSUMPTION A2]** What MediaMTX answers when the hook admits a WHEP session on a path whose source is not ready is outside this
  repository's code. The spec claims only that the hook admits it. The camera is dead, so no media can be delivered either way.
- **[ASSUMPTION A3]** The brief's "Online" means `Healthy`. `StreamState` has no `Online` value (`StreamState.cs:27-35`).

## Out of scope (noted, not changed)

| # | Item | Why it is not in this slice | Severity |
|---|---|---|---|
| 1 | A restart restarts a Degraded stream's window (`StreamHealthWatcher.cs:237-241` for a Degraded stream). A stream Degraded for 4 m 59 s before a restart waits another 5 minutes, and restarts more often than every 5 minutes keep a dead camera Degraded, and admitted by WHEP, indefinitely. | Nothing is mis-announced: the stream is late, not flipped. Fixing it needs the start of the window to survive a restart, which means a persisted instant (a column and a migration) or deriving it from what is persisted. That is more than the smallest change, and it is a design choice. G3 deliberately does not pin the timing inside the window, so such a fix would not have to edit it. | Low to medium. Own issue. |
| 2 | The aggregate permits `Offline → Degraded` (`Stream.cs:235-258` has no guard), although spec 002 FR-004 and `StreamState.cs:9-15` list no such edge. | After this slice nothing requests it. Tightening it is a domain change with its own choice between throwing and ignoring. Throwing would turn this very defect into a logged refusal every 2 s per dead camera. | Low. Own issue if wanted. |
| 3 | `ReportStreamHealthCommand.cs:9-10` and the watcher's summary (`StreamHealthWatcher.cs:18-19`) say a command is dispatched only "when the observation would cause a transition". The watcher dispatches for every stream on every sweep (`:150-152`). | A stale comment, outside the lines this slice touches (CLAUDE.md comment rule). | Low. |
| 4 | `degradedSince` entries of streams retired outside the read-to-dispatch race are never removed: the query excludes Retired rows (`:94-98`), so the removal at `:132` is reached only in the race. | Bounded by the number of retired cameras. No behaviour depends on it. | Negligible. |
