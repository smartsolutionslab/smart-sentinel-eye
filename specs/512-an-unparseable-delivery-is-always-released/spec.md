# Feature Specification: An unparseable MQTT delivery is always recorded, then released

**Feature Branch**: `fix/3300-unparseable-mqtt-message-acked`

**Created**: 2026-12-13. **Revision 2**: 2026-12-13, after the adversarial pass (`b9073875`), which ran 42 wrong fixes against a fix
written as the plan described it and caught 41. The pass found that revision 1 forbade acknowledging a retry write that lands while
stopping, left the unit of work per attempt and the recorder's lifecycle unstated, claimed a test for FR-004 that cannot tell the two
topics apart, and did not bound the memory a pending retry holds. FR-003, FR-004, FR-006 and FR-009 are reworded, FR-013 is new, and
three scenarios are added. Plan *Revision 2* lists every delta.

**Revision 3**: 2026-12-13, after phase 6 read the fix (`dd443845`) against MQTTnet 5.2.0's source. A retry that outlives its MQTT
connection acknowledges on the *next* one, because MQTTnet sends a late acknowledgement on whatever connection the client has now
(premise 13). This PR introduced that for the parse-failure path. FR-014 is new: a delivery is released only on the connection that
delivered it. FR-007, FR-009 and FR-010 are tightened (no retry on the dispatch task at any backoff, stopping waits for a first write
already running, every release is guarded). A5 is rewritten, and three follow-up issues are added under *Out of scope*. Plan
*Revision 3* lists every finding and its decision.

**Status**: Ready for phase 4b once the revision-3 tests exist (tasks.md, Phase 2d). No `[NEEDS CLARIFICATION]` markers remain.
Decisions the lane could not ask about are recorded as marked assumptions (A1-A6).

**Issue**: #3300. **Lane**: autonomous (ADR-0144), `agent:ready`.

**Input**: "EventIngestion: an unparseable MQTT message whose dead-letter write fails is never ACKed and permanently holds an in-flight
slot" (#3300).

**Governing decisions**: spec 020 (FR-001 never release an unrecorded delivery, FR-004 recover without human intervention, FR-005 a
stated and recorded bound, FR-009 no single delivery blocks the flow), ADR-0175 (the ingest path blocks rather than sheds; nothing is
dropped), ADR-0095 and ADR-0096 (mosquitto, MQTTnet, MQTT 3.1.1 pinned), ADR-0038/0046/0066 (hand-written value objects), ADR-0105
(`Ensure.That`), ADR-0050 (`[LoggerMessage]`), ADR-0052 and ADR-0054 (xUnit, Shouldly, hand-written fakes), ADR-0103 (integration via the
Aspire fixture), ADR-0150 (wait for a condition), ADR-0139 and ADR-0144 (red first), ADR-0049 (cancellation tokens; two recorded
deviations, plan *Constitution and ADR check*). The cancellation rule is #3299's: only an
`OperationCanceledException` raised while our own token is cancelled is shutdown (`PersistenceLoopHostedService.cs:527-529`).

**New ADR needed**: **No.** The fix applies decisions already made. Spec 020 FR-001 says a delivery is never released unrecorded. The
persistence loop already retries a failed dead-letter write in-process for as long as it takes (`PersistenceLoopHostedService.cs:252-260,
320-329`), and this spec brings the MQTT parse-failure path into line with it. Value objects that clip foreign text already exist
(`StreamError.Truncating`). The base64 form of a binary body is a representation inside a column that no machine reads (plan,
*Constitution and ADR check*). If a machine consumer of `raw_payload` ever appears, an explicit encoding column is the follow-up, and that
would be a schema decision. Revision 3's FR-014 needs no ADR either. A packet identifier names a delivery only within the connection
that carried it, and that is MQTT 3.1.1 protocol hygiene under ADR-0096's persistent session and spec 020 FR-001. It changes nothing
outside this context, and it does not shed (ADR-0175): an unreleased delivery stays with the broker, which resends it.

**Latency budget (§IV): leg touched: Event → overlay state (≤ 200 ms).** The MQTT subscriber is where that leg starts. Well-formed
deliveries take no changed code path. A parse failure whose first write succeeds does the same work as today, except that an O(n) UTF-8
validity scan replaces an O(n) decode, and a binary body is also base64-encoded. No event takes that path. Before the fix, every failed
dead-letter write removed one broker in-flight slot for good, and once the window was full the leg stopped completing for **every** fab.
After the fix, the handler returns after the one failed attempt, as it does today, and the retries run off MQTTnet's single dispatch task.
No head-of-line time is added on any path. This is reasoned, not measured, and no §IV figure is re-measured. Unchanged and pre-existing:
the first dead-letter write still runs inline, so each parse failure holds the sequential dispatch for one database round trip.
Revision 3 adds one gate acquisition per parse-failure release and one per MQTT connect, and one `TaskCompletionSource` plus one `ContinueWith` per parse failure to track its first attempt. A well-formed delivery's path is untouched.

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
| 13 | *(found, revision 3)* A late acknowledgement goes out on the client's **current** connection, not the one that delivered the message | **True (MQTTnet v5.2.0 source)** | `MqttApplicationMessageReceivedEventArgs.AcknowledgeAsync` calls the client's `AcknowledgeReceivedPublishPacket`, which builds the PUBACK from the event's packet identifier and calls `Send`, which reads the client's `_adapter` field at that moment. `ConnectAsync` replaces `_adapter` on every connect, and `MqttConnectionLoop.RunAsync` reuses one `IMqttClient` for every attempt. So a retry that lands after a reconnect sends the old identifier on the new connection. **The first attempt cannot cross**: `DisconnectCore` awaits the dispatch task (`_publishPacketReceiverTask.WaitAsync`, never skipped, because the dispatch task is never the disconnect's sender) before `Cleanup`, and `ConnectAsync` starts only from `Disconnected`. `ConnectAsync` awaits its `ConnectingAsync` handlers **before** it calls `Cleanup` and creates the new adapter. |
| 14 | *(found, revision 3)* Stopping already waits for a handler in flight, but only after the connection is closed | **True (MQTTnet v5.2.0 source)** | `DisconnectAsync` sends DISCONNECT, then `DisconnectCore` closes the adapter (`_adapter.DisconnectAsync`), *then* awaits the dispatch task. A first write that lands during stop therefore acknowledges on a closed adapter. The send throws, the dispatch loop swallows it (`ProcessReceivedPublishPackets` drops `ObjectDisposedException` and `OperationCanceledException`, and logs anything else to `MqttClientFactory()`'s `MqttNetNullLogger`), and the broker resends the delivery on the next connection, where it is recorded a second time. That is a duplicate, not a loss. |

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

**Independent test**: unit tests over the new recorder with a scripted repository (plan, *Tests*: U1-U12, V1-V7), two unit tests
that drive the real subscriber and the real MQTTnet client against a hand-written broker on the loopback (W1-W2), and one integration
fact (I4). I4 makes `dead_letters` refuse inserts, publishes an unparseable delivery, waits for the logged failure, then lets the
table accept writes again. On the unfixed code the row never appears. After the fix it appears within one maximum backoff.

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

Scenario: the release fails after the first write landed (revision 3)
  Given the first write succeeds
  When acknowledging the delivery throws
  Then a Warning names the topic, nothing escapes to MQTTnet, and the write is not repeated

Scenario: a retry pending when the connection drops is never released on the next one (conflict, revision 3)
  Given a dead-letter write is failing and its retry is pending
  When the MQTT connection drops and the subscriber begins a new one
  Then the pending retry ends without writing again or acknowledging, and a Warning names its topic
  And no acknowledgement for that delivery is ever sent on the new connection
  And the broker's resend of the delivery is recorded and released as a delivery of the new connection

Scenario: a retry write that lands after its connection ended (conflict, revision 3)
  Given a retried write is in flight when the subscriber begins a new connection
  When the write lands
  Then the dead letter is recorded, the delivery is not acknowledged, and a Warning names its topic

Scenario: a new connection waits for a release in progress (revision 3)
  Given a landed write's acknowledgement is being sent
  When the subscriber begins a new connection
  Then the new connection is not made until that acknowledgement has been sent or has failed

Scenario: a first write that lands while stopping (conflict, revision 3)
  Given a delivery's first write is in flight
  When event-ingestion stops
  Then stopping waits for that write
  And its delivery is acknowledged before the client sends DISCONNECT

Scenario: no backoff configured (bad request, revision 3)
  Given IngestRetryOptions has a zero InitialBackoff and MaximumBackoff
  When a delivery's first write fails
  Then recording still returns to MQTTnet's dispatch after that one attempt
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
  dispatch task (spec 020 FR-009), **whatever the backoff, zero included** (revision 3). `IngestRetryOptions` is unvalidated (#3350),
  and with a zero backoff and an attempt that fails without yielding, a retry started on the dispatch task never leaves it.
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
  **Revision 3: the first attempt is covered too.** Stopping MUST also wait for every first attempt already running when it is
  called, and for any retry such an attempt starts while stopping waits. A first write that lands while stopping is released, like a
  retry write that does, before stopping completes. Premise 14 is why: without this wait, MQTTnet's own disconnect waits for the same
  write, but only after it has closed the connection, so the acknowledgement is lost and the delivery is recorded twice.
- **FR-010** An acknowledgement that throws, **after the first write or after a retried write** (revision 3), MUST be logged at Warning
  (`ParseFailureReleaseFailed`) and MUST NOT escape, and the write MUST NOT be repeated. Revision 2 left the first write's release
  unguarded on the belief that MQTTnet logs it. It does not (premise 14), so a failed release left no trace.
- **FR-011** No change to `DeliveryTopic.From`, `RejectionReason.From`, `RawPayload.From`, `TryParseEnvelope`, the persistence loop,
  `Because()`, the schema, the DTO, the endpoint summary or the DI registrations.
- **FR-012** Every new-behaviour test MUST be observed failing before the fix, and its failure quoted in the PR (ADR-0139). The guards
  listed in tasks.md pass **unmodified**.
- **FR-013** Disposing the recorder without stopping it first MUST also end every pending retry under FR-009's rule. That is the
  subscriber's own safety net, for a host that disposes without a clean stop. Disposing does not wait for the retries to end.
  Stopping and disposing are each safe to call more than once and in either order. A delivery recorded after either still gets its
  one inline attempt. If that attempt fails, its retry ends before writing again, without acknowledging, and is named at Warning.
- **FR-014** *(revision 3)* **A delivery MUST be released only on the MQTT connection that delivered it.** MQTTnet acknowledges on the
  client's current connection (premise 13). A release that outlives its connection would send its packet identifier to the next one,
  where the broker may by then have given that identifier to a different delivery and would release it unrecorded. Therefore:
  - A delivery belongs to the connection that is current when `RecordAsync` is entered. The first attempt runs on MQTTnet's dispatch
    task, and that connection cannot end before the attempt does (premise 13), so this is always the delivering connection.
  - When the subscriber's client begins a connection, every retry that belongs to an earlier connection MUST end without releasing its
    delivery, logged at Warning with its topic. "Begins" means MQTTnet's `ConnectingAsync`, which `ConnectAsync` awaits before it
    creates the new connection. A retry that has not yet written ends before writing again. If a write that was already in flight
    lands after the boundary, its dead letter stays recorded and its delivery stays unreleased.
  - A release and the start of a connection MUST NOT overlap. A release already in progress completes, or fails, before the new
    connection is made. A release that starts after the boundary does not acknowledge.
  - The broker resends an unreleased delivery on the new connection, where it is recorded and released as that connection's own.
    Its dead letter may then exist twice (A5). It is never released unrecorded, and nothing is acknowledged on a connection that did
    not deliver it.

## Success criteria

- **SC-001** D1-D10, U1-U12, S1-S2 and I1-I4 are red on the declarations-only commits (T001, T016) and green after the fix. The
  adversary's tests (T008) are green after the fix. The guards are green both before and after. *(Revision 3)* V1-V7 and W1-W2 are
  red on the T018 commit and green after T022-T024, with every test that was green before T018 still green and unmodified.
- **SC-002** Each counterfactual in plan *Tests* turns its named tests red again (1-6 from revisions 1-2, 7-15 from revision 3).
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
- **A5. Duplicates are tolerated, as they already are; loss is not.** *(Rewritten in revision 3.)* Revision 2 said a stale PUBACK
  after a reconnect was pre-existing on this path. It was not: the first attempt cannot cross connections (premise 13), so only the
  retry this spec added could. FR-014 now prevents it. After revision 3 a parse failure can still be recorded twice, in three ways:
  - A commit landed but reported failure, and the retry writes it again under a fresh identifier (A4). `dead_letters`' only key is
    `dead_letter_id` (`DeadLetterConfiguration.cs:17`), so nothing absorbs the second row.
  - A write lands after its connection ended, so its delivery is not released (FR-014), and the broker's resend is recorded too.
  - An acknowledgement throws after the write landed (FR-010), and the broker's resend is recorded too.

  All three are the class of #3349: two rows for one delivery, never zero. The revision-2 duplicate, where an old retry and the
  broker's resend both wrote, is gone, because the old retry ends at the boundary. Pending retries are therefore bounded per
  connection by its in-flight window again, and old retries overlap the next connection's for at most one `MaximumBackoff`.
- **A6. `IngestRetryOptions` is reused, not extended.** It is the existing knob for "how this ingress retries". It is unvalidated (#3350).
  A zero `InitialBackoff` spins the persistence loop, and it would spin this retry too. *Revision 3*: the retry now always leaves the
  dispatch task before its first delay (FR-007), so a zero backoff no longer stalls ingestion. It still spins a thread-pool thread for as
  long as the write fails, and #3350's validation covers that. This spec still adds no local floor.

## Out of scope (recorded, not fixed)

- **jsonb and `\u0000`** (premise 8). **Follow-up issue**: "EventIngestion: an event whose payload JSON contains `\u0000` is retried as
  transient for the whole retry window, and over HTTP probably answers 500". It is bounded today and lives in another class, and it has
  its own design choice. One option is to classify SQLSTATE class 22 as `Rejected` in `StoreOneAsync`. The other is to refuse `\u0000` in
  `Payload.From` at the trust boundary, which would also turn the HTTP path's probable 500 into a 400 (not verified).
- **`Because()` cuts a reason unsafely** (revision 3 reclassifies this: it is a latent fix, not a refactor). **Follow-up issue**:

  > **EventIngestion: `Because()` cuts a rejection reason with `text[..512]`, which can split a surrogate pair or keep a U+0000, and
  > then that rejection is never recorded and its delivery never released**
  >
  > `PersistenceLoopHostedService.Because` (`src/EventIngestion/Infrastructure/Ingress/PersistenceLoopHostedService.cs:344-356`)
  > builds `"{Code}: {Message}"` and cuts it to `RejectionReason.MaximumLength` (512) UTF-16 code units. It has two problems:
  > - If unit 511 is a high surrogate, the stored value ends in a lone surrogate, which a strict UTF-8 encoder refuses.
  > - A U+0000 in the message is passed through unchanged, and PostgreSQL refuses it in `error` (`varchar(512)`) with SQLSTATE 22021.
  >
  > Either way `RecordRejectionAsync` fails and puts the delivery back on `carried`. The next attempt composes the same string, so the
  > rejection is retried forever, never recorded, and its delivery is never released. That is #3300's wedge on the persistence path.
  >
  > **Latent, by reading.** The four messages in `src/EventIngestion/Application/Commands/IngestEventErrors.cs` quote only bounded
  > value objects (`EventIdentifier`, `OccurredAt`, `Kind`, `Fab`, `Source`), so none of them can reach 512 characters or carry
  > U+0000 today. The cut is a trap for the next error that quotes foreign text. Whether Npgsql's encoder throws on a lone surrogate is
  > to be confirmed by the red test, not assumed.
  >
  > **Fix**: `return RejectionReason.Truncating(text);`. Spec 512 FR-003 escapes U+0000 and cuts without splitting a pair. Add a red unit
  > test on `Because` (it is `internal` for exactly that) with a message whose unit 511 is a high surrogate and one containing U+0000.
  > This is behaviour-changing, so the colour is red. Related: #3300, spec 512.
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
  is unreachable. Moving it off dispatch would change the healthy path's timing, which is beyond this bug. *Revision 3 keeps this
  (finding E), on three grounds:*
  - It is pre-existing. `develop`'s capture is the same inline write with `CancellationToken.None`.
  - While the database is unreachable, the deliveries held behind the write could not be stored either.
  - A short inline timeout would cancel commits that may still land, which is A5's first duplicate.

  The recorder's class summary is corrected to say that dispatch is held for the first attempt and never for a retry. It said
  "never held".
- **Stopping can let MQTTnet acknowledge deliveries nobody processed.** (Pre-existing. This PR widens the window by the recorder's stop
  time.) **Follow-up issue**:

  > **EventIngestion: while the MQTT subscriber stops, deliveries MQTTnet dispatches after the handler is removed are acknowledged
  > without reaching the ingest channel or `dead_letters`**
  >
  > `MqttSubscriberHostedService.StopAsync` first detaches `OnMessageReceived`, then cancels and awaits the connection loop, then
  > (since spec 512) awaits the parse-failure recorder, and only then disconnects. Until the disconnect, MQTTnet's dispatch loop keeps
  > dequeuing PUBLISH packets the broker had already sent. With no handler attached, `MqttApplicationMessageReceivedEventArgs.AutoAcknowledge`
  > keeps its default of `true` (MQTTnet v5.2.0, `ProcessReceivedPublishPackets`). So each such delivery is PUBACKed without being
  > written to the channel or dead-lettered, and the broker discards its copy. That breaks spec 020 FR-001 (never release an
  > unrecorded delivery), and it is invisible: MQTTnet's client logs to `MqttNetNullLogger`.
  >
  > The window runs from the handler's removal to the disconnect. Spec 512 lengthens it: the recorder's stop now waits for a first
  > dead-letter write already running (bounded by Npgsql's timeouts) and for retries ending. It is widest when stopping during a
  > database outage. During such an outage the broker's in-flight window is usually already full of unacknowledged events, so it sends
  > little new. Unmeasured.
  >
  > **Fix sketch**: keep the handler attached until the client has disconnected, and make it decline once stopping has begun: set
  > `AutoAcknowledge = false` and return. The delivery then stays with the broker's persistent session and is resent on the next
  > connection. A handler blocked in `IIngestChannel.WriteAsync` during stop also needs a look, because MQTTnet's `DisconnectAsync`
  > waits for the dispatch task with no timeout. Red test: the loopback-broker harness from spec 512's
  > `MqttSubscriberAcknowledgementTests` sends a PUBLISH after `StopAsync` has begun and asserts that no PUBACK for it arrives.
  > Related: #3300, spec 020 FR-001, ADR-0175.
- **The persistence loop can acknowledge on a later connection.** (Pre-existing. It is the same defect FR-014 closes for parse
  failures.) **Follow-up issue**:

  > **EventIngestion: a stored event's acknowledgement can go out on a later MQTT connection than the one that delivered it, and
  > release a different delivery**
  >
  > MQTTnet sends a late acknowledgement on the client's current connection: `AcknowledgeAsync` → `AcknowledgeReceivedPublishPacket`
  > → `Send` reads `_adapter` at send time (MQTTnet v5.2.0). The subscriber reuses one `IMqttClient` across reconnects. So an
  > `IngestDelivery` whose completion sits in the ingest channel or on the persistence loop's `carried` list across a reconnect is
  > acknowledged, once stored, on the **new** connection, carrying the **old** connection's packet identifier.
  >
  > Usually that identifier names the broker's resend of the same event, which the loop deduplicates by `EventIdentifier`, so it is
  > benign. Once the broker has reused the identifier for another delivery, it releases that delivery before it is stored. That
  > happens after the 16-bit identifier space wraps, or after the broker's session state was restored from its persistence file or
  > lost. A crash before the store then loses it, which breaks spec 020 FR-001. It also breaks `IMqttClient`'s documented rule that
  > `ConnectAsync` must not run concurrently with sends.
  >
  > Spec 512 FR-014 closes this for parse failures with a connection generation, advanced from `ConnectingAsync` under a release gate.
  > The same boundary for `MqttDeliveryCompletion` (capture the generation at delivery, and skip a stale acknowledgement because the
  > resend is deduplicated) would close it here. The red test is spec 512's W1 shape with a well-formed event in place of the
  > unparseable one. Related: #3300, #3349, spec 020 FR-001.
- **Notes to add to existing issues** (no new issue):
  - **#3349**: "Spec 512 adds three more ways for a parse failure to be dead-lettered twice, all the same class as this issue:
    a retried commit that landed but reported failure (a fresh identifier per attempt, and `dead_letters`' only key is
    `dead_letter_id`), a retry write that lands after its connection ended (spec 512 FR-014: not released, so the resend is
    recorded too), and an acknowledgement that throws after a landed write. One identifier per delivery would absorb only the first,
    and would need SQLSTATE 23505 on the primary key classified as 'already recorded'."
  - **#3350**: "Spec 512's `ParseFailureRecorder` reads `IngestRetryOptions` too. Its retry now yields before its first delay, so a zero
    `InitialBackoff` no longer holds MQTTnet's dispatch task (spec 512 FR-007, test V7). A zero backoff still spins the retry on a
    thread-pool thread for as long as the write fails, and validation here would cover both consumers."
