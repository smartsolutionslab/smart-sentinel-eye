# Feature Specification: An unparseable MQTT delivery is always recorded, then released

**Feature Branch**: `fix/3300-unparseable-mqtt-message-acked`

**Created**: 2026-12-13. **Revision 2**: 2026-12-13, after the adversarial pass (`b9073875`), which ran 42 wrong fixes against a fix
written as the plan described it and caught 41. The pass found that revision 1 forbade acknowledging a retry write that lands while
stopping, left the unit of work per attempt and the recorder's lifecycle unstated, claimed a test for FR-004 that cannot tell the two
topics apart, and did not bound the memory a pending retry holds. FR-003, FR-004, FR-006 and FR-009 are reworded, FR-013 is new, and
three scenarios are added. Plan *Revision 2* lists every delta.

**Status**: Ready for phase 4b once the revision-2 tests exist (tasks.md, Phase 2c). No `[NEEDS CLARIFICATION]` markers remain.
Decisions the lane could not ask about are recorded as marked assumptions (A1-A6).

**Issue**: #3300. **Lane**: autonomous (ADR-0144), `agent:ready`.

**Input**: "EventIngestion: an unparseable MQTT message whose dead-letter write fails is never ACKed and permanently holds an in-flight
slot" (#3300).

**Governing decisions**: spec 020 (FR-001 never release an unrecorded delivery, FR-004 recover without human intervention, FR-005 a
stated and recorded bound, FR-009 no single delivery blocks the flow), ADR-0175 (the ingest path blocks rather than sheds; nothing is
dropped), ADR-0095 and ADR-0096 (mosquitto, MQTTnet, MQTT 3.1.1 pinned), ADR-0038/0046/0066 (hand-written value objects), ADR-0105
(`Ensure.That`), ADR-0050 (`[LoggerMessage]`), ADR-0052 and ADR-0054 (xUnit, Shouldly, hand-written fakes), ADR-0103 (integration via the
Aspire fixture), ADR-0150 (wait for a condition), ADR-0139 and ADR-0144 (red first). The cancellation rule is #3299's: only an
`OperationCanceledException` raised while our own token is cancelled is shutdown (`PersistenceLoopHostedService.cs:527-529`).

**New ADR needed**: **No.** The fix applies decisions already made. Spec 020 FR-001 says a delivery is never released unrecorded. The
persistence loop already retries a failed dead-letter write in-process for as long as it takes (`PersistenceLoopHostedService.cs:252-260,
320-329`), and this spec brings the MQTT parse-failure path into line with it. Value objects that clip foreign text already exist
(`StreamError.Truncating`). The base64 form of a binary body is a representation inside a column that no machine reads (plan,
*Constitution and ADR check*). If a machine consumer of `raw_payload` ever appears, an explicit encoding column is the follow-up, and that
would be a schema decision.

**Latency budget (§IV): leg touched: Event → overlay state (≤ 200 ms).** The MQTT subscriber is where that leg starts. Well-formed
deliveries take no changed code path. A parse failure whose first write succeeds does the same work as today, except that an O(n) UTF-8
validity scan replaces an O(n) decode, and a binary body is also base64-encoded. No event takes that path. Before the fix, every failed
dead-letter write removed one broker in-flight slot for good, and once the window was full the leg stopped completing for **every** fab.
After the fix, the handler returns after the one failed attempt, as it does today, and the retries run off MQTTnet's single dispatch task.
No head-of-line time is added on any path. This is reasoned, not measured, and no §IV figure is re-measured. Unchanged and pre-existing:
the first dead-letter write still runs inline, so each parse failure holds the sequential dispatch for one database round trip.

## The issue's premises, checked (`develop` at `29287670`, by reading, with two local probes; nothing in the stack was run)

| # | Claim in #3300 | Verdict | Evidence |
|---|---|---|---|
| 1 | An unparseable delivery is written to `dead_letters` before it is ACKed | **True** | `MqttSubscriberHostedService.cs:127` sets `AutoAcknowledge = false`. `:145-148` acknowledges only when `CaptureDeadLetterAsync` returns true. |
| 2 | If that write fails there is no in-process retry and no ACK | **True** | `:338-346` logs `DeadLetterCaptureFailed` and returns false. Nothing keeps the delivery. MQTTnet sends no PUBACK when `AutoAcknowledge` is false and `AcknowledgeAsync` is never called: `ProcessReceivedPublishPackets` acknowledges only `if (eventArgs.AutoAcknowledge)` (MQTTnet source), and no timeout acknowledges on the caller's behalf. |
| 3 | The broker redelivers only on reconnect, where it fails again | **True (documented, not observed)** | The broker is mosquitto 2.0.18 (`src/AppHost/mosquitto/Dockerfile:12`). Its 1.5 changelog says outgoing messages "are no longer retried after a timeout period. Messages will be retried when a client reconnects." The session is persistent (MQTT 3.1.1 pinned, `cleanSession=false`, `MosquittoConnectionFactory.cs:70-75`), so a reconnect resends the delivery. A permanent cause then fails again. **So the comment at `:139-144` is wrong**: "Unacknowledged, the broker brings it back and the capture is retried" assumes an in-session redelivery that mosquitto does not make. |
| 4 | A non-JSON body containing `0x00` is rejected by Postgres `text` (22021) | **True (by reading; I1 observes it)** | `:326` decodes with `Encoding.UTF8.GetString`, which maps `0x00` to U+0000. `raw_payload` is `text` (`DeadLetterConfiguration.cs:48-52`), and PostgreSQL refuses U+0000 in text with SQLSTATE 22021. **Related, not a wedge:** a body that is not valid UTF-8 and has no `0x00` is decoded to U+FFFD and stored lossily, then acknowledged. That loses evidence silently. |
| 5 | A topic longer than 256 characters makes `DeliveryTopic.From` throw | **True** | `DeliveryTopic.cs:24-31` is called inside the `try` at `:333` and caught at `:338`, which returns false. It is reachable: the subscription `fab/+/+/+` matches any four-level topic, `DeviceIdentifier` caps a segment at 64 so the delivery is a parse failure, and the dev ACL grants `scenario-simulator` `fab/<fab>/plc/#` (`src/AppHost/mosquitto/acl.txt`). |
| 6 | 2000 in-flight slots; one binary message a second exhausts them in about 33 minutes, after which nothing reaches event-ingestion for any fab | **True, with a location** | The limit is broker-side: `max_inflight_messages 2000` (`src/AppHost/mosquitto/mosquitto.conf:59`). The client speaks 3.1.1, so no client Receive Maximum applies. One client (one `ClientId`, `fab/+/+/+`) carries every fab, and 2000 s is about 33 min. `deploy/helm/mosquitto/values.yaml` does not set the limit itself. After that, mosquitto 2.0 queues up to `max_queued_messages` (default 1000) and then **drops** QoS 1 messages. That is #3301. |
| 7 | Fix: sanitise the payload (base64 or escape NUL), clamp the topic the way `Because()` clamps the reason, retry transient failures in-process | **Shape right; two corrections** | `Because()` (`PersistenceLoopHostedService.cs:344-356`) **does not run on this path**. The subscriber passes its reason to `RejectionReason.From` unclamped (row 9). Escaping NUL alone is ambiguous against a payload that literally contains the text `\u0000`, and it still loses invalid UTF-8 (row 4). This spec uses base64 behind a marker (FR-001). |
| 8 | Related: JSON with `\u0000` passes `Payload.From`, jsonb rejects it (22P05), and it is retried as transient for five minutes (`PersistenceLoopHostedService.cs:410-423`) | **True, but bounded, so not in this slice** | A probe confirms `Payload.From` accepts it. The write fails, so the delivery is `Failed`, then carried, then `Rejected` after `MaximumRetryWindow` (5 min by default, 90 s in `AppHost.cs:413`). `RecordRejectionAsync` then writes the canonical JSON, whose escape is six ASCII characters that `text` accepts, and the delivery is released. One slot is held for the window, and healthy events keep flowing through the singles path (FR-009). It is not a permanent wedge. **Follow-up issue** (*Out of scope*). |
| 9 | *(found, not in the issue)* The rejection reason can exceed 512 characters and can carry U+0000 | **True (probed)** | `JsonException.Message` embeds the JSON path. A 700-character property name gave a 787-character message, and `{"a\u0000b": x}` put a raw U+0000 into the message. The subscriber builds `"envelope parse failed: " + ex.Message` (`:222`) and passes it to `RejectionReason.From` (`:333`). `error` is `varchar(512)` (`DeadLetterConfiguration.cs:54-58`). Either case wedges exactly like rows 4 and 5. |
| 10 | *(found)* A **transient** failure wedges too | **True (by reading)** | A single database blip during the capture leaves the delivery unacknowledged until the next reconnect (row 3). When the database recovers, nothing retries the write. This breaks spec 020 FR-004. |
| 11 | *(found)* MQTTnet dispatches deliveries one at a time | **True** | A single `_publishPacketReceiverTask` runs `ProcessReceivedPublishPackets`, which awaits each handler (MQTTnet source on GitHub; the 5.2.0.1603 assembly in use carries the same members). A retry **inside** the handler would therefore hold every fab's deliveries behind it. The comment at `MqttSubscriberHostedService.cs:48-49` ("dispatches handlers concurrently") is inaccurate but harmless, and is left alone (*Out of scope*). |
| 12 | *(found)* A token-less cancellation on the first write escapes unretried | **True (by reading; no concrete source identified)** | `:338` excludes every `OperationCanceledException`, although the write passes `CancellationToken.None`, so no token of ours exists. By #3299's rule such an exception is not shutdown. Today it escapes the handler, and the delivery stays unacknowledged with nothing to retry it. |

## User Scenarios & Testing

### User Story 1 — Every unparseable delivery's evidence is storable (Priority: P1)

An operator investigating a misbehaving gateway finds every delivery it sent that could not be parsed in the dead-letter list. That
includes binary bodies, deliveries on over-long topics, and deliveries whose parse error quotes hostile JSON. Each delivery is then
released, so the gateway cannot wedge ingestion for the other fabs, however long it keeps sending.

**Why this priority**: it closes every known *permanent* cause, which is the issue's 33-minute failure. It can ship alone.

**Independent test**: domain unit tests over the three value-object factories, unit tests over the subscriber's pure
`ToUnparseableDelivery`, plus three integration facts that publish real deliveries through mosquitto and read `dead_letters` (plan,
*Tests*: D1-D10, S1-S2, I1-I3). On the unfixed code no row ever appears. After the fix it appears within seconds.

```gherkin
Scenario: a binary body containing NUL bytes (the issue)
  Given event-ingestion is subscribed to fab/+/+/+
  When a gateway publishes the bytes 08 00 12 05 to fab/hamburg/plc/<device>
  Then a ParseFailure dead letter is recorded for that topic with fab "hamburg"
  And its raw payload is "base64:CAASBQ==", which decodes to exactly the published bytes
  And the delivery is acknowledged

Scenario: a body that is not valid UTF-8 is no longer mangled
  When a gateway publishes the bytes C3 28
  Then the raw payload is "base64:wyg=" rather than text with a replacement character

Scenario: a text body keeps its verbatim form (must not regress)
  When a gateway publishes the text "{not json"
  Then the raw payload is "{not json", byte for byte

Scenario: a text body that happens to begin with the marker (conflict)
  When a gateway publishes the text "base64:abc"
  Then the raw payload is "base64:YmFzZTY0OmFiYw==", so a value that starts with "base64:" is always base64

Scenario: a topic longer than the column (bad request)
  When a gateway publishes to fab/hamburg/plc/<a 300-character device segment>
  Then a dead letter is recorded whose topic is the first 255 characters followed by "…"
  And its fab is "hamburg", because attribution is read from the full topic and not from the cut one
  And the full topic is still in the rejection log line

Scenario: a cut that removes a level separator does not lose the fab (bad request)
  Given a delivery on fab/hamburg/<a 300-character source segment>/dev-1
  When its dead letter is built
  Then its topic is the first 255 characters followed by "…", which has only three levels
  And its fab is still "hamburg", because it is read from the full topic

Scenario: a parse error that quotes a NUL (bad request)
  When a gateway publishes {"a\u0000b": x}
  Then a dead letter is recorded whose error contains the six characters \u0000 and no U+0000
  And its raw payload is the published text, verbatim

Scenario: attribution and visibility are unchanged (auth)
  Given a delivery whose address names no legal fab
  When it is recorded
  Then its fab is null and it is visible to no operator, exactly as before
```

### User Story 2 — A dead-letter write that fails is retried until it lands, without holding up other deliveries (Priority: P1, after US1)

When the database cannot take a dead letter for a moment, the delivery stays with the broker, and event-ingestion keeps trying the write
by itself. Once the write lands, the delivery is released. Nobody has to restart anything, and no other delivery waits for it.

**Why this priority**: after US1 the only causes left are outages and causes nobody has named yet. Without US2, each of them still
holds a slot until the next reconnect. The issue needs both stories, and they ship in one PR.

**Independent test**: unit tests over the new recorder with a scripted repository (plan, *Tests*: U1-U12), and one integration fact
(I4). I4 makes `dead_letters` refuse inserts, publishes an unparseable delivery, waits for the logged failure, then lets the table accept
writes again. On the unfixed code the row never appears. After the fix it appears within one maximum backoff.

```gherkin
Scenario: a write that fails once lands on retry, without a reconnect (the issue)
  Given dead_letters refuses inserts
  When an unparseable delivery arrives
  Then the failure is logged at Error and the delivery is not acknowledged
  And when dead_letters accepts inserts again
  Then the dead letter is recorded within one maximum backoff and the delivery is acknowledged
  And "recorded after N attempts" is logged

Scenario: other deliveries do not wait (conflict with the flow)
  Given a dead-letter write is failing
  Then recording returns at once and the next delivery is handled while the retry continues

Scenario: an outage that outlasts the retry window
  Given a dead-letter write has been failing for MaximumRetryWindow
  Then that is logged once at Error, with the exception
  And the delivery stays unacknowledged and the write keeps being retried at MaximumBackoff

Scenario: shutdown during a retry
  When event-ingestion stops while a dead-letter write is still failing
  Then no further attempt is made, nothing is acknowledged, and a Warning names the topic
  And the delivery stays with the broker, which resends it on the next connection

Scenario: a retry write that lands while stopping (conflict)
  Given a retried dead-letter write is in flight and does not stop when asked, as a commit already on the wire does not
  When event-ingestion stops
  Then stopping waits for that write
  And because the dead letter now exists, the delivery is acknowledged exactly once, before stopping completes
  And no shutdown Warning names it, because it was recorded

Scenario: disposed without a clean stop
  Given dead-letter writes are failing and a retry is pending
  When the recorder is disposed without being stopped first
  Then the pending retry ends without acknowledging, and a Warning names its topic
  And a delivery that arrives afterwards gets its one inline attempt, and no retry follows it

Scenario: the release fails after the write landed
  Given a retried write succeeds
  When acknowledging the delivery throws
  Then a Warning is logged, nothing escapes, and stopping still completes
```

*Bad request / auth for US2*: no input surface of its own. It writes what US1 built. Fab scoping and the broker ACL are unchanged.

## Requirements

- **FR-001** A dead letter's raw payload MUST be built from the delivery's bytes as follows. If the bytes are valid UTF-8, contain no
  `0x00` and do not begin with `base64:`, the payload is that text, verbatim. Otherwise it is `base64:` followed by the standard base64
  of the bytes. Empty bytes give `""`.
- **FR-002** A dead letter's topic MUST fit its column. A topic of up to 256 characters is kept exactly. A longer topic is cut to its
  first 255 characters followed by `…` (U+2026). The cut MUST NOT split a UTF-16 surrogate pair.
- **FR-003** A dead letter's rejection reason MUST fit its column and MUST NOT contain U+0000. Each U+0000 becomes the six characters
  `\u0000`, and the result is then cut to 512 characters without splitting a surrogate pair. The reason is cut silently, as `Because()`
  already does. **The escape is deliberately not reversible.** A reason that already contains the six characters `\u0000` reads the
  same as one whose NUL was escaped, because a backslash is not escaped. That is acceptable for the reason and not for the payload,
  which is why FR-001 uses base64 behind a marker instead. The reason is an explanation for people, and no code parses it. The
  payload is the evidence, and its stored form must decode back to the published bytes. Escaping the backslash as well would rewrite
  every path and escape that a parser message quotes, for a reader who never decodes it. So a reason without U+0000 is stored
  character for character.
- **FR-004** The fab MUST still be read from the full, uncut topic (`TryParseFab`), and the full topic MUST still be logged by
  `RejectingMqttDelivery`. *What tests this*:
  - **S1 discriminates the fab half.** It drives the subscriber's pure `ToUnparseableDelivery` with a topic whose cut removes a level
    separator, so a fab read from the cut topic would be null.
  - **I2 does not discriminate it, and is not claimed to.** The dev ACL lets a publisher write only `fab/<fab>/plc/#` and
    `fab/<fab>/inference/#`, so the first three levels and their separators take at most 22 characters. A 255-character cut can
    therefore never remove a separator, and the full and the cut topic name the same fab.
  - **Two things hold by construction, and no test reads them.** That the subscriber builds the record only through
    `ToUnparseableDelivery` is held by there being exactly one call site. That the full topic is logged is held because
    `RejectingMqttDelivery(topic, error)` is unchanged and receives the handler's `topic`, not the record's.
- **FR-005** A delivery MUST NOT be acknowledged unless its dead letter has been written (spec 020 FR-001).
- **FR-006** When the first write fails, whatever the exception (a token-less `OperationCanceledException` included), the write MUST be
  retried in-process. Retries wait `InitialBackoff`, doubling up to `MaximumBackoff` (the existing `IngestRetryOptions`). On success
  the delivery is acknowledged. **Each attempt, the inline one and every retry, is its own unit of work.** It opens its own DI
  scope, and with it its own `DbContext`, then builds a fresh dead letter, adds it, saves, and disposes the scope. No scope, context
  or repository is reused across attempts: EF keeps a failed `SaveChanges`' added entities tracked, so a reused context would insert
  every earlier attempt's row on the first success. A failure anywhere in the attempt is a failed attempt and is retried. That
  includes opening the scope, resolving the repository, building or adding the letter, and saving.
- **FR-007** Recording MUST return to MQTTnet's dispatch after the first attempt, whether or not it succeeded. Retries MUST NOT run on the
  dispatch task (spec 020 FR-009).
- **FR-008** The stated bound (spec 020 FR-005). The retry has no give-up point. Once a write has been failing for
  `MaximumRetryWindow`, that is logged **once** at Error with the latest exception, and retrying continues at `MaximumBackoff`. Rationale:
  plan, *Why the retry has no give-up point*.
- **FR-009** On stop, a pending retry MUST make no further attempt and MUST end **without acknowledging an unrecorded delivery**,
  logged at Warning with its topic. A retry write in flight is asked to stop through our stopping token, but the request may not be
  honoured: a commit already on the wire does not stop. **If that write lands anyway, the dead letter exists, and the delivery MUST be
  acknowledged exactly once, before stopping completes, with no shutdown Warning.** Holding it back would protect nothing, and it
  would guarantee a second row when the broker resends the delivery on the next connection. Every pending retry therefore ends in
  exactly one of two ways. Either it is recorded and released once, or it is unrecorded, unreleased and named at Warning. Never both,
  and never neither. Stopping MUST complete only after every pending retry has ended, and before the MQTT client is disconnected, so
  that the acknowledgement of a write that landed can still be sent.
- **FR-010** An acknowledgement that throws after a retried write MUST be logged at Warning and MUST NOT escape.
- **FR-011** No change to `DeliveryTopic.From`, `RejectionReason.From`, `RawPayload.From`, `TryParseEnvelope`, the persistence loop,
  `Because()`, the schema, the DTO, the endpoint summary or the DI registrations.
- **FR-012** Every new-behaviour test MUST be observed failing before the fix, and its failure quoted in the PR (ADR-0139). The guards
  listed in tasks.md pass **unmodified**.
- **FR-013** Disposing the recorder without stopping it first MUST also end every pending retry under FR-009's rule. That is the
  subscriber's own safety net, for a host that disposes without a clean stop. Disposing does not wait for the retries to end.
  Stopping and disposing are each safe to call more than once and in either order. A delivery recorded after either still gets its
  one inline attempt. If that attempt fails, its retry ends before writing again, without acknowledging, and is named at Warning.

## Success criteria

- **SC-001** D1-D10, U1-U12, S1-S2 and I1-I4 are red on the declarations-only commits (T001, T016) and green after the fix. The
  adversary's tests (T008) are green after the fix. The guards are green both before and after.
- **SC-002** Each counterfactual in plan *Tests* turns its named tests red again.
- **SC-003** `dotnet build -c Release` is clean, `dotnet format --verify-no-changes` passes on the touched projects, and Domain coverage
  stays at or above 90 % (ADR-0065).
- **SC-004** Phase 5 observes both stories end to end: a binary delivery listed as base64 by `GET /events/dead-letters`, and a write
  that failed once landing after the table recovered, with "recorded after N attempts" in the log.

## Assumptions (marked; the lane could not ask)

- **A1. The base64 form needs no schema change.** Nothing parses `raw_payload`. The DTO is a `string`, no UI renders it, and only
  `UnknownEventType` rows are ever promoted, and their payload is canonical JSON. The marker is self-describing to a human reader and
  unambiguous by FR-001's third clause.
- **A2. The ellipsis marks the cut topic, and the full topic lives in the log.** `RejectingMqttDelivery` already logs it at Warning, at the
  same instant.
- **A3. A topic never contains U+0000.** MQTT 3.1.1 §1.5.3 forbids it, and mosquitto closes a publisher that sends one. FR-002 therefore
  does not escape NUL.
- **A4. `RejectedAt` is the time of the write that lands.** It is not the time of arrival. This matches `RecordRejectionAsync`, which also
  captures afresh on each attempt. A fresh identifier on each attempt also means a commit whose outcome was unknown cannot collide on
  the primary key forever.
- **A5. Duplicates are tolerated, as they already are.** Suppose a reconnect resends a delivery while its retry is pending. The resent
  copy is recorded and acknowledged as a new delivery, and the pending retry records a second row and acknowledges the old handle. This
  is the class of #3349, and the persistence loop's `carried` list has the same property. A stale PUBACK after a reconnect is pre-existing
  in both paths (plan, *Risks*). It follows that pending retries are bounded per connection, not per outage: each reconnect during an
  outage can add up to another in-flight window's worth (plan, *Risks*).
- **A6. `IngestRetryOptions` is reused, not extended.** It is the existing knob for "how this ingress retries". It is unvalidated (#3350),
  so a zero `InitialBackoff` would spin this retry as it spins the persistence loop. #3350's validation covers both, and this spec does
  not add a local floor.

## Out of scope (recorded, not fixed)

- **jsonb and `\u0000`** (premise 8). **Follow-up issue**: "EventIngestion: an event whose payload JSON contains `\u0000` is retried as
  transient for the whole retry window, and over HTTP probably answers 500". It is bounded today and lives in another class, and it has
  its own design choice. One option is to classify SQLSTATE class 22 as `Rejected` in `StoreOneAsync`. The other is to refuse `\u0000` in
  `Payload.From` at the trust boundary, which would also turn the HTTP path's probable 500 into a 400 (not verified).
- **`Because()` consolidation.** `Because()` could call `RejectionReason.Truncating`, which would also close its latent surrogate split.
  That is a refactor with a fix inside it, so it is two changes and not this one. Optional and low priority.
- **The comment at `MqttSubscriberHostedService.cs:48-49`** (premise 11). It is wrong, but the field it explains is not touched here, and
  rewriting it invites removing an `Interlocked` that is harmless. Recorded only.
- **#3301** (mosquitto drops QoS 1 messages past `max_queued_messages`) and **#3349** (a refused delivery is recorded twice after a failed
  acknowledgement) are related and stay separate.
- **A broker size limit.** **Follow-up issue**: "mosquitto: no publish size limit, so a pending dead-letter retry can hold an arbitrarily
  large body in event-ingestion's memory for a whole database outage". `src/AppHost/mosquitto/mosquitto.conf` sets no size limit, so
  MQTT 3.1.1's 268,435,455-byte maximum is the only cap. Plan *Risks* gives the bound and why it is accepted here. A limit
  (`message_size_limit`) is a broker configuration decision in #3301's file, and it is not this fix. It also needs weighing against
  ADR-0175: an oversize publish would be refused at the broker, which sheds at the edge, so it may need that ADR amended rather than
  only a config line.
- **The inline first write.** It still blocks dispatch for one round trip per parse failure, and for the connect timeout if the database
  is unreachable. Moving it off dispatch would change the healthy path's timing, which is beyond this bug.
