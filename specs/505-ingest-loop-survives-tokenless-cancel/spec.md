# Feature Specification: A cancellation that is not ours must not stop the ingest loop

**Feature Branch**: `fix/3299-ingest-loop-survives-tokenless-cancel`

**Created**: 2026-12-10

**Status**: Ready for plan. No `[NEEDS CLARIFICATION]` markers remain.

**Issue**: #3299. **Lane**: autonomous (ADR-0144), `agent:ready`.

**Input**: "EventIngestion: a token-less `OperationCanceledException` escapes the persistence loop and stops the host" (#3299).

**Governing decisions**: ADR-0175 (the ingest channel blocks rather than sheds, and that ADR already records that a blocked subscriber
can trip MQTT keep-alive, which is this defect's trigger), ADR-0096 (MQTTnet 5 with a hand-rolled reconnect loop), ADR-0036 (smallest
change), ADR-0050 (the existing `[LoggerMessage]` lines are reused), ADR-0139 (red first), ADR-0144 (lane). **No new ADR is needed.** The
rule "an `OperationCanceledException` is a shutdown only when our own token is cancelled" was already decided and applied to
`MqttConnectionLoop` (`IsShutdown`, commit `b91feb87`). This spec applies the same rule to the sibling loop and leaves the loop's design alone.

**Latency budget (§IV): leg touched: Event → overlay state (≤ 200 ms).** Happy path: no effect. An exception filter is evaluated only
when something has thrown, so nothing is added to the success path. Failure path: today one token-less cancellation stops the process, and
the leg stops completing for every later event until someone restarts it (under Aspire in dev the resource stays exited). After the fix:
- a failed acknowledgement costs the leg nothing, because the event was stored and its integration event published before the PUBACK;
- a failed store costs the affected delivery the backoff the loop already applies to any transient failure (200 ms initial, doubling to
  10 s, inside a 5 min window, `IngestRetryOptions`).

No figure is re-measured.

## The issue's premises, checked (2026-12-10, `origin/develop` at `397f8ad2`)

| # | Claim in #3299 | Verdict | Evidence |
|---|---|---|---|
| 1 | Four catch filters in the persistence loop use `ex is not OperationCanceledException` | **True** | `PersistenceLoopHostedService.cs:275` (`CompleteAsync`: the acknowledgement), `:320` (`RecordRejectionAsync`: the dead-letter write), `:371` (`TryStoreBatchAsync`), `:410` (`StoreOneAsync`). |
| 2 | The outer catch matches only when `stoppingToken` is cancelled | **True** | `:100`, `catch (OperationCanceledException ex) when (stoppingToken.IsCancellationRequested)`. |
| 3 | So a token-less OCE faults the `BackgroundService`, and the default `StopHost` ends the process | **True (framework source read)** | An OCE escaping `ExecuteAsync` leaves `ExecuteTask` *Canceled*. `Host.TryExecuteBackgroundServiceAsync` (dotnet/runtime `release/10.0`, `Host.cs:187-203`) returns quietly only if `ApplicationStopping` is already requested. Otherwise it logs `BackgroundServiceFaulted` and, under `StopHost`, calls `StopApplication()`. `HostOptions.BackgroundServiceExceptionBehavior` defaults to `StopHost` (`HostOptions.cs:59-60`), and nothing in `src/EventIngestion` overrides it. |
| 4 | `MqttConnectionLoop.IsShutdown` already handles this bug class | **True** | `MqttConnectionLoop.cs:208-209`, used at `:152`, `:184`, `:240`; outer form at `:73`. |
| 5 | When a blocked PUBACK's socket is closed, MQTTnet 5 surfaces a bare `new OperationCanceledException()` | **True by reading at the pinned version (5.2.0.1603); not observed live** | The path runs `MqttDeliveryCompletion.StoredAsync/AbandonedAsync` (`MqttSubscriberHostedService.cs:176-180`) → `MqttClient.AcknowledgeReceivedPublishPacket` (v5.2.0 `MqttClient.cs:379-393`) → `Send` (`:888-894`) → `MqttChannelAdapter.SendPacketAsync` (`:204-246`) → `WrapAndThrowException` (`:437`). There, `SocketError.OperationAborted` → `throw new OperationCanceledException()` (`:452-454`); the Windows `COMException 0x800703E3` takes the same branch (`:465-467`). The keep-alive is 30 s (`MosquittoConnectionFactory.cs:75`). |
| 6 | (Implicit) There are other token-less sources on the loop's path | **None identified on the storage path; filters changed anyway** | The channel reads take only the stopping token (`BoundedIngestChannel.cs:89`, `PersistenceLoopHostedService.cs:121,131`). `src/EventIngestion` has no `CancelAfter`, `CreateLinkedTokenSource` or `CommandTimeout`. The storage path has no `HttpClient`. A Npgsql command timeout is reported as `NpgsqlException` wrapping `TimeoutException`, not as an OCE (Npgsql's documented behaviour, not re-verified at 10.0.3). The other three filters change for the reason `MqttConnectionLoop` changed all three of its own: **the exception's type does not say whose cancellation it is**, and a dependency that starts raising one would reopen this defect silently. |

**Consequence, priced.** Before the fix nothing is *lost*: stored rows are committed, and every unacknowledged delivery is still held by
the broker's persistent session (MQTT 3.1.1, `cleanSession=false`, `MosquittoConnectionFactory.cs:74`). The cost is availability: a broker
blip that blocks one PUBACK ends the process, which is the scenario the spec-020 acknowledgement guard (`:262-281`) was written to survive.

## User Scenarios & Testing

### User Story 1: The persistence loop survives a cancellation it did not ask for (Priority: P1)

The MQTT broker stops reading. A PUBACK write blocks and keep-alive closes the socket, so the acknowledgement throws a bare
`OperationCanceledException`. Event ingestion keeps running: the delivery takes the ending any other failure at that point would give it,
and the next delivery is stored and acknowledged.

**Why this priority**: it is the whole defect. One story, one slice.

**Independent test**: `PersistenceLoopHostedServiceTests` drives the real loop against the real ingest handlers and in-memory
repositories. A fake completion, repository or dead-letter repository throws `new OperationCanceledException()` at each of the four sites
while the stopping token is live, and the test asserts the loop is still storing and acknowledging afterwards. A guard test cancels the
stopping token mid-acknowledgement and asserts the loop still ends as a shutdown.

**Acceptance scenarios**

```gherkin
Scenario: an acknowledgement cancelled by no token of ours (the reported case)
  Given the persistence loop is running and its stopping token is not cancelled
  And deliveries A and B have arrived and store
  When acknowledging A throws an OperationCanceledException
  Then the failure is logged as an acknowledgement failure
  And B is stored and acknowledged
  And the loop is still running

Scenario: a batch store cancelled by no token of ours
  Given the persistence loop is running and its stopping token is not cancelled
  When storing an arrived batch throws an OperationCanceledException
  Then the batch falls back to storing one delivery at a time
  And each delivery that stores is acknowledged

Scenario: a single store cancelled by no token of ours (bad-request analogue: a transient failure)
  Given a delivery is being stored on its own and the stopping token is not cancelled
  When the store throws an OperationCanceledException
  Then the delivery is kept unacknowledged and retried after the backoff
  And once a retry stores it, it is acknowledged
  And had it kept failing past the retry window, it would be recorded as a dead letter, as for any transient failure

Scenario: a dead-letter write cancelled by no token of ours
  Given a delivery no rule will accept, and the stopping token is not cancelled
  When recording it as a dead letter throws an OperationCanceledException
  Then the delivery is not acknowledged
  And the record is retried on a later cycle, and the delivery is released only once it is recorded

Scenario: a cancellation from stopping the service is still a shutdown (conflict: must not regress)
  Given the persistence loop is acknowledging a delivery
  When the service is stopped and the acknowledgement throws because the stopping token was cancelled
  Then the loop ends as a shutdown, logging "Persistence loop stopping"
  And no acknowledgement failure is logged
  And the delivery is not retried
```

*Auth*: N/A. The loop is an internal hosted service with no endpoint, no caller and no scope. Nothing here changes who may send or read
events.

### Edge cases

- **A token-less OCE raised just as shutdown begins.** Our token is cancelled by then, so it is treated as shutdown. This is correct, and
  it is what `MqttConnectionLoop` does.
- **`TaskCanceledException`** (HttpClient's timeout shape) is an `OperationCanceledException`, so the same rule covers it.
- **An OCE carrying some other cancelled token while ours is live** is a failure, not a shutdown. The predicate reads *our* token's state,
  not `exception.CancellationToken`, because EF Core and Npgsql can surface our own cancellation with a linked token or none.
- **After a disconnect every acknowledgement fails.** Each delivery still in the channel logs one `AcknowledgementFailed` warning, bounded
  by the channel's capacity (5,000, ADR-0175). Today's code already does this for every non-OCE acknowledgement failure, and this spec does
  not change it.
- **A rejected delivery whose acknowledgement fails** is redelivered after the reconnect, refused again, and can be recorded a second time:
  a `DeadLetter` carries no event identity to deduplicate on. This already happens for every acknowledgement failure today; it is
  **unchanged and out of scope**, and recorded here so it is not mistaken for covered.
- **A batch committed and then cancelled** (for example, a cancellation raised after `CommitAsync`). The fallback singles find
  `EventAlreadyIngested` and end *Stored*, so the idempotency rule absorbs it and no row is duplicated.

## Requirements

- **FR-001** An `OperationCanceledException` raised inside the persistence loop while the stopping token is **not** cancelled MUST be
  handled at the site that raised it, exactly as that site handles any other exception:
  - acknowledgement: log `AcknowledgementFailed` and continue;
  - dead-letter write: log `IngestAbandonFailed`, keep the delivery and retry;
  - batch store: log `BatchFellBackToSingles` and store one at a time;
  - single store: log `IngestDispatchFaulted`, end *Failed*, carry and retry.
- **FR-002** An `OperationCanceledException` raised while the stopping token **is** cancelled MUST still reach the outer catch (`:100`) and
  end the loop as a shutdown. That means no retry, no failure log line, and nothing acknowledged that was not acknowledged already.
- **FR-003** The decision whether an exception is a shutdown MUST read the stopping token's state, using the same predicate as
  `MqttConnectionLoop.IsShutdown`: `exception is OperationCanceledException && cancellationToken.IsCancellationRequested`.
- **FR-004** Spec 020's promises are unchanged:
  - nothing is acknowledged before it is stored or recorded (spec 020 FR-001, FR-008);
  - a redelivered event is stored exactly once (FR-003);
  - one failing delivery does not block the others (FR-009).
- **FR-005** The fix adds no log message, setting, retry mechanism or production file. The existing per-site log lines and
  `IngestRetryOptions` apply. `Log.cs` and the DI modules are not touched.
- **FR-006** The new-behaviour tests MUST be observed failing on the unfixed code, and that output quoted in the PR (ADR-0139).

## Success criteria

- **SC-001** The four new-behaviour tests (plan §Tests) are red on `397f8ad2` and green after the fix. The shutdown guard is green both
  before and after. Every pre-existing test in `PersistenceLoopHostedServiceTests` passes with its assertions **unmodified**.
- **SC-002** `dotnet build -c Release` is clean, and `EventIngestion.Infrastructure.Tests` is green.
- **SC-003** In CI, the Docker integration job's event-ingestion tests (`RestartLosesNothingIntegrationTests`,
  `MqttResubscribeAfterBrokerOutageIntegrationTests`) stay green. That is regression evidence, not a reproduction: the MQTTnet trigger is
  established by reading, and the loop's contract is what the tests pin.

## Out of scope: siblings with the same filter, noted and not changed

EventIngestion has two hosted services:
- `PersistenceLoopHostedService`, the `BackgroundService` this spec fixes;
- `MqttSubscriberHostedService`, an `IHostedService` whose loop is `MqttConnectionLoop`. That loop is already correct, with the token-bound
  form at `:73`, `:152`, `:184` and `:240`.

Four other sites in the context carry the same `ex is not OperationCanceledException` filter. None of them can stop a *running* host:

| Site | What a token-less OCE does there | Severity |
|---|---|---|
| `MosquittoConnectionFactory.cs:51`: initial MQTT token mint, on `IHostedService.StartAsync` | Escapes `StartAsync`, so the host goes `FailedToStart`, the very failure the comment at `:36-44` says the catch exists to prevent. Masked today only because the resilience handler raises `TimeoutRejectedException` first (`MqttConnectionLoop.cs:203-205`). | Medium. **Recommend its own issue.** |
| `MqttSubscriberHostedService.cs:338`: parse-failure dead-letter capture, saved with `CancellationToken.None` | Any OCE there is token-less by construction. It escapes `OnMessageReceived` into MQTTnet's `ProcessReceivedPublishPackets`, which swallows OCE silently (v5.2.0 `MqttClient.cs:700-702`). The delivery stays unacknowledged and is redelivered, as on a capture failure, but our `DeadLetterCaptureFailed` line is skipped. | Low (a lost log line). |
| `Api/EventIngestStore.cs:74`: HTTP ingest | Escapes the endpoint as an unhandled exception, so the caller gets a 500 instead of the designed `503 EVENT_NOT_STORED`. Nothing was stored, so a retry is safe either way. | Low. |
| `Persistence/EventRepository.cs:100`: domain-event dispatch inside `SaveAsync` | Skips the remaining dispatches and propagates as itself instead of in the aggregate; the commit is skipped either way. After this fix the loop treats it as a failed store. Characterised as intended by `EventRepositorySaveCharacterisationTests.A_cancellation_during_dispatch_propagates_as_itself_and_stops_the_save`. | None after this fix. |

The concurrent #3294 `EventPartitionRolloverHostedService` (not on `origin` at the time of writing) is reported to use the token-bound
outer form `catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)`, which is consistent with FR-003. Its
inner filters, if any, should be checked against FR-003 when it lands.
