# Feature Specification: The broker's queue is sized for the outage ingest rides out

**Feature Branch**: `fix/3301-mosquitto-queue-limit`

**Created**: 2026-12-13

**Status**: Ready for plan. No `[NEEDS CLARIFICATION]` markers remain. Decisions the lane could not ask about are recorded as marked
assumptions (A1-A6). **Revision 2** (adversary findings):
- FR-005 now requires the *limits* to reach the conf production loads. It no longer requires the dev file itself, which cannot serve
  production.
- A new section, *What this PR claims, and what it does not*, separates holding a backlog from draining it, and R4 now records the drain.
- The `atoi` wording is corrected: a negative result is clamped to unlimited.
- Follow-ups F5 and F6 are new.

**Revision 3** (phase-6 review):
- The §IV argument now covers all four places 2.0.18 reads `max_queued_messages`, not just one.
- *What this PR claims* gains (a), a latent recovery-path stall that goes away, and (b), a new exposure, which is follow-up F7.
- `max_queued_bytes` is described as what it is: a bound on the queued payload.
- The plan's verification notes the persistent dev stack.
- The 168 B floor is labelled as a floor.
- The tasks' evidence is corrected.
- `IngestThroughputMeasurementTests` changes meaning.
- Filed follow-ups are cited by number.
- New task T017 corrects the conf's "memory bound" comment.

**Issue**: #3301. **Lane**: autonomous (ADR-0144), `agent:ready`.

**Input**: "Mosquitto: max_queued_messages is unset, so the broker drops QoS 1 events when ingestion stalls instead of applying
back-pressure" (#3301).

**Governing decisions**: ADR-0175 (the ingest channel blocks rather than sheds, and its Consequences accept that sustained overload
"still eventually sheds, just at the broker rather than here"; this spec states *where*), ADR-0095 (mosquitto 2.0.x, a persistent session
store), ADR-0096 (MQTTnet, MQTT 3.1.1 pinned, `cleanSession=false`), ADR-0159 (one deployment has one broker and serves one or more
fabs), ADR-0153 (one event-ingestion instance, so one subscriber client), ADR-0118 (one telemetry sink per environment, none in
production yet), ADR-0103 (integration tests run on the Aspire fixture), ADR-0139 and ADR-0144 (red first). The promises are spec 006
NFR-002, NFR-003 and NFR-005, and spec 020 FR-004, FR-005, FR-013 and SC-001. Spec 020's research R1 is the precedent. It set
`max_inflight_messages` with a config line and nothing else.

**New ADR needed**: **No.** This sets the size of a queue the ADRs already rely on, which is a parameter, as spec 020's
`max_inflight_messages 2000` was. ADR-0175's stance is kept: the queue stays bounded and the broker sheds past the bound. The bound moves
from an inherited default to a stated value. **The lane would have to stop** if the answer were "the broker must never drop" (an
unbounded queue). That reverses ADR-0175's accepted consequence and is a human's decision. It is not the answer here: mosquitto 2.0 has no
disk-backed queue (premise 8), so "unbounded" means unbounded memory.

**ADR-0175's Context is stale, and its Decision is not.** The Context says the full channel "blocks the MQTT subscriber". Since spec 020's
deferred acknowledgement, the broker's in-flight window holds the subscriber long before the channel can fill (premise 6). Writing the
addendum belongs to a human, so it is recorded as follow-up F2.

**Latency budget (§IV): leg touched: Event → overlay state (≤ 200 ms).** That leg starts at the broker → subscriber hop.

**Steady state: no effect.** 2.0.18 reads `max_queued_messages` in four places. In steady state each one reaches the same outcome at 300 000
as at 1 000:
- **`db__ready_for_queue`** (`database.c:100-135`). `db__message_insert` calls it only after `db__ready_for_flight` has refused, which
  happens only when 2 000 deliveries are already unacknowledged (`database.c:499-520`). In steady state the window is far from full.
- **`packet__queue`** (`lib/packet_mosq.c:157`). This caps a client's serialized-but-unwritten packets, and is the only one of the four
  that is consulted for every outgoing packet.
  - `packet__queue` calls `packet__write` at once (`:187`). That writes until the socket returns `EAGAIN` and decrements
    `out_packet_count` for each packet fully written (`:243`, `:331`).
  - The count is therefore non-zero only while the client's socket is not keeping up. While event-ingestion reads its socket, which its
    handler lets it do because the channel never fills (premise 6), the count stays near zero.
  - So the comparison is false under either value. During a stall, too, the window is full and the broker sends nothing new to it.
- **The QoS 0 branch of `db__ready_for_flight`** (`database.c:59-75`). It makes the same `out_packet_count` comparison, false for the same
  reason. Ingest is QoS 1 in any case.
- **`handle__publish`'s `QUOTA_EXCEEDED`** (`handle_publish.c:387`). This is reached only through `process_bad_message`, that is, only for
  a refused publish: too large, not authorised, or over the incoming quota (`goto process_bad_message` at `:231-316`). It is not on an
  accepted event's path.

So every accepted event takes the same branch it takes today, and the cost of an integer comparison does not change. No .NET code changes
behaviour; the C# edits are comments. This is reasoned from source, not measured, and no §IV figure is re-measured. Off the steady state
the second and third reads *do* change outcomes: see (a) and (b) under *What this PR claims, and what it does not*.

**During recovery from a stall** the change trades loss for lateness: the events the old limit dropped now arrive, late by the length of the stall plus the time to drain the backlog. Spec 020 FR-004
and SC-001 ask for exactly that, and it already happened for the roughly 5 000 events the old limit held. **How late depends on a drain
rate nobody has measured.** See *What this PR claims, and what it does not*.

## The issue's premises, checked

`develop` at `7d493245`. mosquitto is **2.0.18** (`src/AppHost/mosquitto/Dockerfile:12`). The source and man pages were read from the
repository's own vendored tarball, with its SHA-256 checked against `Dockerfile:25`. Nothing was run.

| # | Claim in #3301 | Verdict | Evidence |
|---|---|---|---|
| 1 | `max_inflight_messages 2000` is set, nothing sets `max_queued_messages`, so the default applies | **True** | `mosquitto.conf:59`. The file has no `max_queued_*` line. The 2.0.18 defaults are `max_queued_messages 1000` and `max_queued_bytes 0` (no byte limit) (`conf.c:193-195`; `mosquitto.conf.5`). Both options are global and apply to every client, counted per client. |
| 2 | The comments (FR-013/FR-022) claim that queue depth "slows the plant floor" | **True, and the claim is false** | `mosquitto.conf:55-58` says "FR-013 relies on this queue depth to slow the plant floor down rather than dropping what it sends". Six more comments say the full channel stops the subscriber, and one operator guide relies on that (FR-004 lists them). Nothing in MQTT 3.1.1 slows a QoS 1 publisher on a subscriber's behalf (premise 4). The FR-013 in question is spec 020's. Spec 006's FR-013 is about partitioning, so that citation is ambiguous as well as wrong. Spec 020's verification §5 saw the offered rate fall from 866/s to 398/s and read it as "the publishers are slowed — FR-013 in as many words". That fall cannot be back-pressure: the PUBACK goes out when the message is routed (premise 4). It is incidental contention, and it does not prevent a drop once the queue is full. |
| 3 | With 2 000 in flight and 1 000 queued, further QoS 1 messages are silently dropped | **True in substance; the 2.0.18 arithmetic differs** | `db__ready_for_queue` (`database.c:100-135`) compares `queued_count12`, which counts queued messages only and not in-flight ones (`database.c:162-170`), *minus* `inflight_maximum` against `max_queued_messages` (`:128`). **A connected subscriber** therefore holds 2 000 in flight plus 3 000 queued, **5 000**, before drops start. **An offline subscriber** (a restart, which is NFR-005's case) gets no in-flight allowance (`:121-125`) and holds **1 000**. Past either figure, `db__message_insert` drops the message (`:522-533`, `:536-547`). |
| 4 | The publisher is still acknowledged | **True** | The drop returns `2`. `subs__send` propagates only `1` (`subs.c:100-106`), and `handle__publish` PUBACKs every non-MQTT-5 publisher unconditionally (`handle_publish.c:336-339`). The plant floor gets a success acknowledgement for a message no subscriber will ever receive. |
| 5 | At 50 ev/s that is 60 s of stall, exactly SC-001's interruption | **The arithmetic is off; the conclusion stands** | With 2.0.18's real 5 000 it is 100 s at 50 ev/s. At the rated **1 000 ev/s** (NFR-002) the broker holds about **5 s** of a storage stall and about **1 s** of a restart, against SC-001's 60 s and the 5-minute retry window (`IngestRetryOptions.cs:31`). SC-001's own test publishes **20** events (`OutageRecoveryIntegrationTests.cs:39`), so it never reached the limit. |
| 6 | Because 2 000 in flight is below the channel's 5 000, `FullMode.Wait` can never fire | **True in steady state** | The MQTT handler is the channel's only writer (`MqttSubscriberHostedService.cs:157`). The HTTP paths stopped using the channel in spec 020. A delivery is acknowledged only after it is stored or abandoned (`:173-181`), so the channel holds at most the 2 000 unacknowledged deliveries of a connection. In a stall the loop carries up to about 1 200 (`MaximumCarried` plus one 200-delivery take, `PersistenceLoopHostedService.cs:69,132`), and the channel holds the rest of the window, about 800-1 000. `Wait` is reachable only when reconnects during a stall stack redeliveries on undrained deliveries from earlier connections. ADR-0175's blocked-duration instrument therefore does not fire on the MQTT path in practice, and `IngestChannelSaturation`'s "depth at or near capacity means stuck" never comes true. |
| 7 | Deploy side | **No second copy exists** | `deploy/helm/mosquitto/` is a values sketch, not a chart (`README.md:3-8`). It names a ConfigMap wrapping `mosquitto.conf` (`values.yaml:41-43`), and that ConfigMap was never written. The sketch carries no broker options. Its `resources.limits.memory: 512Mi` (`values.yaml:49-51`) is the only stated memory envelope for the broker. **And the dev file cannot be production's.** It listens in plaintext on 1883, loads the seeded dev `password_file` and logs with `log_type all`, while production is meant to listen on TLS 8883 (`mosquitto.conf:3-4`, `values.yaml:37-39`). No production conf exists anywhere (F5). |
| 8 | *(found, not in the issue)* The queue is durable | **No** | `persistence true` with the default `autosave_interval 1800` (`conf.c:156`) writes the in-memory database every 30 minutes and on a clean exit. A crash or an OOM kill loses everything queued since the last save. A bigger queue makes that worse, which is why FR-002 bounds its queued payload. Follow-up F3 (#3386). |
| 9 | *(found)* A drop is visible | **Barely** | mosquitto logs `Outgoing messages are being dropped for client %s.` at NOTICE **once per connection**: `is_dropping` is reset only on CONNECT (`handle_connect.c:253`). It also counts every drop in the broker-wide `$SYS/broker/publish/messages/dropped`, published every 10 s (`sys_tree.c:335-338`; `WITH_SYS_TREE` is on, `config.mk:58`). Nothing in this repository reads `$SYS`. With `log_type all` the one NOTICE line sits among a debug line per PUBLISH. Follow-up F1. |

## What this PR claims, and what it does not

**It claims that the broker *holds*.** Through a storage stall or a restart, mosquitto keeps up to 300 000 deliveries or 256 MiB for
event-ingestion without dropping any. That is five minutes at 1 000 events/s. R1-R3 guard the numbers; R4 and A-1 show the broker
honouring them past the old limits. The steady-state path is unchanged.

**It does not claim that ingest *drains* faster than the rated rate.** Holding a backlog and clearing it are different properties.
- Only the second decides how late events are after a stall.
- The only measured figure is spec 020's **398/s, a floor**. That harness could not reach the 5 000/s spec 006 sizes for, and called it
  "not established either way" (`specs/020-durable-ingest-ack/verification.md` §5).
- Nothing shows that a 2 000-delivery window with acknowledge-after-store sustains more than 1 000/s.
- R4's green run now **records** a drain rate (SC-007). That is one local observation: one topic, one fab, a 6 000-event backlog, a
  developer machine. It is not a capacity figure, and this PR asserts no threshold on it.

**What follows, stated rather than claimed.** Take a stall of length *T* at arrival rate *a*, followed by a sustained drain rate *d*:
- **If *d* > *a***, the backlog clears in *T·a / (d − a)*. Until then every new event waits behind it, outside §IV's event → overlay leg.
  That is the recovery cost this change accepts in place of loss.
- **If *d* ≤ *a***, the backlog never clears. Ingest then cannot keep up at the rated rate even without a stall, which is an NFR-002
  failure this PR neither causes nor fixes. But the deeper queue changes its symptom: today the excess is dropped after about 5 s; after
  this change events run up to five minutes late, and only then are dropped. That would make the five-minute sizing wrong in the
  opposite direction. **F6** records it. This PR does not resize on an unmeasured number.

**The throughput measurement changes meaning.** `IngestThroughputMeasurementTests` (category `Measurement`, local only) offers 150 000
events at 5 000/s for 30 s.
- Before this change, the broker dropped everything past about 5 000 that ingest had not yet taken.
- After it, the broker queues them, and the test times their drain to completion (its `DrainLimit` is 10 minutes).
- Its "stored", "end to end" and latency figures are therefore **not comparable** with the runs spec 006 and spec 020 quote. An earlier
  figure counted what survived the drop; a new one counts a backlog cleared.
- That makes it the tool for F6: it is the one existing harness that drives a deep backlog at above the rated rate and times it.

**Off the steady state, two outcomes change: one for the better, one for the worse.** Both come from `packet__queue`
(`lib/packet_mosq.c:157-166`). It now caps every client's serialized-but-unwritten packets at 300 000 instead of 1 000. Neither outcome
has been observed; both are read from source.
- **(a) A latent recovery-path stall goes away.**
  - On reconnect, mosquitto resends the whole in-flight window in one loop (`handle_connect.c:322-324`, `database.c:1174-1188`). If the
    socket stops accepting partway (`EAGAIN`), the rest wait as unwritten packets.
  - With the old cap of 1 000, every packet past it was freed and counted as dropped. But `packet__queue` still returned success, so the
    delivery was marked `wait_for_puback` (`database.c:1130`). As far as the broker knew, it had been sent.
  - 2.0 has no in-session retry (`retry_interval` is gone, `conf.c:1922-1923`). That delivery held a window slot and never reached
    event-ingestion until the next reconnect resent it. It was not lost, but it was late by an unbounded amount, and each one shrank the
    window.
  - At 300 000 the whole 2 000-delivery window fits. Whether the old cap was ever hit is unknown: it needed more than 1 000 resends unwritten
    at once.
- **(b) A new exposure.** Every client's unwritten-packet queue can now reach 300 000 packets, and nothing bounds it in bytes:
  `max_queued_bytes` is not consulted there. QoS 1 and 2 deliveries cannot fill it, because the in-flight window caps them at 2 000. Two
  things can:
  - **QoS 0 deliveries to a subscriber whose socket is not keeping up.** The QoS 0 branch of `db__ready_for_flight` admits them while
    `out_packet_count < max_queued_messages` (`database.c:59-75`). Its byte check counts in-flight payload, not unwritten packets.
    - Nothing in this repository subscribes at QoS 0 (`MqttConnectionLoop.cs:236` uses QoS 1).
    - The static ACL grants `topic read` only to `event-ingestion` (`acl.txt:13`). The JWT plugin's grants are not analysed here.
  - **A publisher that keeps writing but stops reading.** Each QoS 1 publish is PUBACKed (`handle_publish.c:336-339`), and the PUBACKs
    pile up in that publisher's queue.
    - Before, they were dropped past 1 000, so the publisher missed its acks and resent. Now up to 300 000 accumulate.
    - `QUOTA_EXCEEDED` at `handle_publish.c:387` does not catch this, because it runs only on the refused-publish path.

  The cost is per misbehaving client and adds up across clients. It falls outside FR-002's bound and outside R3's sizing:
  - a PUBACK is a few bytes plus packet and allocator overhead;
  - a QoS 0 PUBLISH carries its topic and payload, and until #3387 nothing limits a payload's size.

  Past the pod's 512 Mi the result is an OOM kill, which loses the queue since the last autosave (premise 8, #3386). This is the same
  class of exposure as #3387: an authenticated client exhausting broker memory. It needs a misbehaving client, whereas the drop this PR
  removes happens in every stall longer than about 5 s. So the trade is taken, and **F7** records the exposure. This PR does not close
  it.

**It claims nothing about production.** No production conf exists (premise 7, F5). The limits are stated where a chart author will look
(FR-005).

**It claims nothing about alerting.** See F1 and ADR-0118.

## User Scenarios & Testing

### User Story 1 - A stall at the rated rate loses nothing the broker accepted (Priority: P1)

A plant floor sends at the rate the system is sized for. Ingestion stalls, either because storage is away or because event-ingestion is
restarting, for anything up to the window the service already promises to retry for. When it returns, every event the broker accepted
during the stall is stored, exactly once. A stall longer than that window still sheds at the broker, as ADR-0175 accepts, but at a stated
bound rather than an inherited one.

**Why this priority**: it is the whole defect. One story, one slice: a config change plus corrected comments.

**Independent test**: a guard in `Architecture.Tests` reads `mosquitto.conf` and the deploy sketch. It needs no Docker and is red on
`develop` because the limits are unset. An Aspire integration fact stalls one fab's storage and publishes 8 000 events, past 2.0.18's
5 000 for a connected client. It is red on `develop` with about 5 000 stored and green after. A local-only adversary fact does the same
with the subscriber stopped, past the offline 1 000. Plan *Tests* names all three.

**Acceptance scenarios**

```gherkin
Scenario: storage stalls while a plant sends past the old default (the issue)
  Given event-ingestion is subscribed and one fab's storage is unavailable
  When a device of that fab publishes 8 000 events at QoS 1
  Then nothing for that fab is stored while the stall lasts
  And after storage returns, all 8 000 are stored, each exactly once

Scenario: event-ingestion is offline while a plant sends (the tightest case)
  Given event-ingestion has stopped and its persistent session remains at the broker
  When a device publishes 3 000 events at QoS 1
  And event-ingestion starts again
  Then all 3 000 are stored, each exactly once

Scenario: the configured queue covers the retry window at the rated rate (contract)
  Given src/AppHost/mosquitto/mosquitto.conf
  Then max_queued_messages is set, non-zero, and at least the ingest retry window times 1 000 events/s
  And max_queued_bytes is set, non-zero, a plain integer mosquitto reads correctly, and at least 512 bytes per queued message
  And the deploy sketch's memory limit holds max_queued_bytes plus the per-message floor for the full count

Scenario: a stall that outlasts the bound (conflict: the accepted shed)
  Given a stall long enough to fill max_queued_messages or max_queued_bytes
  Then the broker drops further QoS 1 messages for event-ingestion and still PUBACKs their publishers
  And it logs "Outgoing messages are being dropped for client event-ingestion." once for that connection
  And it counts each drop in $SYS/broker/publish/messages/dropped
```

The fourth scenario is mosquitto 2.0.18's recorded behaviour (premises 3, 4 and 9). It is **not tested**: filling 300 000 messages is not
a test anyone should run in CI. F1 makes it observable.

*Bad request*: a limit mosquitto would misread, with no error.
- 2.0.18 parses both options with `atoi` into an `int` (`conf.c:1692-1699`), so `max_queued_bytes 256MB` silently becomes **256 bytes**.
- A negative result is **clamped to 0, which means unlimited** (`conf.c:1694`, `:1698`). That covers `-1`, and in practice a value outside
  `int`'s range, which `atoi` does not reject and turns into a truncated or negative number.

The guard parses strictly, rejecting a suffix, a sign or anything above `int.MaxValue`, and fails on each. A misspelled option name makes mosquitto refuse to start ("Unknown configuration variable", `conf.c:2190`), which fails the
fixture's boot loudly.
*Auth*: N/A. No ACL, scope, identity or topic changes.

## Requirements

- **FR-001** `src/AppHost/mosquitto/mosquitto.conf` MUST set `max_queued_messages` explicitly to at least the ingest retry window
  (`IngestRetryOptions.MaximumRetryWindow`'s default, 5 minutes) times the rated rate (1 000 events/s), which is **300 000**. It MUST
  NOT be `0` (unbounded).
- **FR-002** The same file MUST set `max_queued_bytes` explicitly. The value MUST be non-zero, written as a plain decimal integer no
  larger than 2³¹-1 (beyond that mosquitto may read it as negative and clamp it to unlimited), and at least 512 bytes per queued message
  at the full count. Value: **268 435 456** (256 MiB).
  - **What it bounds is the queued payload, not the queue's memory.** It counts `payloadlen` only (`database.c:165-178`): not the topic,
    the structs, or the client-id strings. It is checked before an insert against what is already queued (`database.c:126`), so the
    message that crosses it is still queued.
  - Without a publish size limit (F4, #3387), that one message can be as large as MQTT allows (`MQTT_MAX_PAYLOAD`, 268 435 455 B), which
    is as large as the bound itself.
  - It does not reach the unwritten-packet queue at all (*What this PR claims*, (b)).
  - It is still needed, because the count alone bounds nothing in bytes. A body accepted by ingest may carry up to 64 KiB
    (`Payload.MaximumBytes`), and the broker accepts larger. An OOM-killed broker loses its whole queue (premise 8), which is worse than a
    bounded drop.
- **FR-003** `max_inflight_messages` stays at 2 000. `BoundedIngestChannel`'s capacity and `FullMode.Wait` stay as they are
  (ADR-0175). No .NET behaviour changes.
- **FR-004** Every comment that says the channel holds the subscriber, or that queue depth slows the plant floor, MUST be corrected:
  `mosquitto.conf:46-58`, `BoundedIngestChannel.cs:7-14`, `IIngestChannel.cs:8-12`, `MqttSubscriberHostedService.cs:23-28` and
  `:153-156`, `PersistenceLoopHostedService.cs:61-68`, the stall guide at `IngestChannelSaturation.cs:28-35`, and
  `BoundedIngestChannelTests.cs:108-110`. `IngestRetryOptions.cs:25-31` gains a pointer to the broker limit it is coupled to. Corrected
  comments give a short why and may point at ADR-0175. They carry no spec, FR or issue numbers (CLAUDE.md, *Comments*).
- **FR-005** The queue settings (`max_inflight_messages`, `max_queued_messages` and `max_queued_bytes`, at FR-001 and FR-002's values)
  MUST reach whatever conf production loads. The broker's memory limit MUST hold `max_queued_bytes` plus per-message overhead.
  - No production conf exists, and the dev file cannot be one (premise 7).
  - This PR states the requirement where a chart author will read it: one bullet in `deploy/helm/mosquitto/README.md`, under *What a real
    chart would still need*, and one comment on `values.yaml`'s `resources.limits.memory`.
  - It writes no production conf and changes no value. F5 carries the real conf.
- **FR-006** Every new-behaviour test MUST be observed failing on the unchanged configuration, with the failure quoted in the PR
  (ADR-0139).
- **FR-007** These tests pass **unmodified**: `OutageRecoveryIntegrationTests`' existing fact, every assertion in
  `BoundedIngestChannelTests`, `MqttResubscribeAfterBrokerOutageIntegrationTests`, `PoisonDeliveryEscapeIntegrationTests` and
  `MqttPublishGrantTests`.

## Success criteria

- **SC-001** The guard's three facts are red on `develop` (the limits are unset) and green after.
- **SC-002** The integration fact (8 000 events published during a partition stall) is red on `develop` with about 5 000 stored, and
  green after, with `distinct == total`.
- **SC-003** The adversary's offline fact (category `Disruptive`, local only) is red on `develop` with about 1 000 of 3 000 stored, and
  green after.
- **SC-004** Counterfactual: with `max_queued_messages` set back to `1000`, SC-002's fact is red again. This shows the fact measures the
  broker limit and not something incidental.
- **SC-005** The mosquitto container's log contains `Outgoing messages are being dropped for client event-ingestion` during SC-002's red
  run and does not contain it during the green run (phase 5, by hand). This shows the broker did the dropping.
- **SC-006** `dotnet build -c Release` is clean. `dotnet format --verify-no-changes` passes on the touched projects. FR-007's tests are
  green and unmodified.
- **SC-007** R4's green run reports its own drain figures, taken from the stored rows' `ingested_at`. `Event.Ingest` stamps it at the store
  attempt that succeeds (`Event.cs:57,66`). R4 reports:
  - the span and events/s from the first stored row to the last;
  - the same for the queued backlog alone, rows 2 001-8 000 in `ingested_at` order, past the 2 000-delivery window.

  The PR quotes both, with the machine they ran on, as an observation (see *What this PR claims*). No assertion is made on them. **A
  backlog rate below 1 000/s goes into F6's text as the reason to revisit the sizing.**

## Assumptions (marked: the lane could not ask)

- **A1. The rated rate is 1 000 events/s per broker.** Spec 006 NFR-002 says 1 000 events/s per fab. ADR-0159 moved the scale target
  to *per deployment*, and one deployment has one broker and one subscriber. Spec 020's plan states "~1k events/s nominal" at that scale.
  A deployment that sustains more must raise both limits; the config comment gives the arithmetic. NFR-003's burst (6 000 ev/s for 30 s,
  at most 180 000 even if nothing drains) fits inside the count.
- **A2. The outage to survive is the retry window, 5 minutes, not SC-001's 60 s.** `IngestRetryOptions.MaximumRetryWindow` is spec 020
  FR-005's stated bound, chosen "comfortably longer than the sixty seconds SC-001 names, because a deploy or a failover can take
  minutes". If the broker held only 60 s, that stated window would be a promise the broker breaks, and NFR-005's restart, where only the
  queue counts (premise 3), would be uncovered. *Rejected alternative*: 60 000 / 64 MiB, which costs less memory and covers SC-001
  only. The window can be overridden per deployment (`EventIngestion:IngestRetry`), so a deployment that changes it must change
  `mosquitto.conf` as well. Both comments say so, and the guard binds the defaults.
- **A3. Queued bodies average 512 B or less.** The scenario simulator's largest body, a detection cue, is about 350 B
  (`MqttSampleMapper.cs`). Real device payloads are unknown. 256 MiB averages about 895 B per message at the full count. With larger
  bodies the byte bound binds first and the window shrinks: at a 4 KiB average, SC-001's 60 s at 1 000 ev/s still holds.
- **A4. Per-message overhead is taken as a floor, not an estimate.**
  - **168 B is a floor**: the raw LP64 struct sizes in mosquitto 2.0.18, `sizeof(mosquitto_msg_store)` 112 B plus
    `sizeof(mosquitto_client_msg)` 56 B. That excludes the topic, the client-id strings, the allocator, and the payload overshoot FR-002
    allows.
  - R3 and the `memory_limit` guard check against that floor, so they catch gross mis-sizing, not marginal sizing.
  - **The realistic figure is about 0.4 KB per message**, an estimate including strings and allocator, not a measurement. That is roughly
    390 MB at both bounds, under the sketch's 512 Mi.
  - **Sizing the production broker is #3390's job** (F5). It needs a measured footprint, plus headroom for (b) under *What this PR
    claims*.
- **A5. In this slice, a drop is visible through what mosquitto already emits**: the NOTICE line and the `$SYS` counter (premise 9).
  Turning the counter into a metric is F1. Alerting has no sink to fire from until ADR-0118's production sink exists. The issue's
  "alert on broker drops" is therefore deferred, not done.
- **A6. The red thresholds follow 2.0.18's arithmetic** (premise 3): 5 000 for a connected subscriber and 1 000 for an offline one.
  8 000 and 3 000 leave a margin of about 3 000 and 2 000. Background traffic on the same client only lowers the red count further.

## Out of scope: follow-ups for the lane coordinator to file

- **F1 (#3385). EventIngestion: a broker drop has no count on the dashboard.** Bridge `$SYS/broker/publish/messages/dropped` into the ingest
  meter (the `sse.ingest.*` space, beside `IngestChannelSaturation`). This needs a separate subscription, because `$SYS` is not matched
  by `fab/+/+/+` and must not reach the envelope parser, where it would be dead-lettered. It also needs an `acl.txt` read grant and a
  resubscribe after every connect (ADR-0096's amendment, item 2). It meets spec 020 FR-006 and SC-007 for the broker-drop case, which
  today's record misses: the in-process "recovered N of N" says nothing of events the broker dropped. Alerting waits on ADR-0118.
- **F2 (#3384). ADR-0175 needs an addendum (human; not `agent:ready`).** Its Context describes the channel holding the subscriber, which has been
  unreachable since spec 020 (premise 6). Its blocked-duration instrument stays silent on the MQTT path. Its Decision is unaffected.
- **F3 (#3386). mosquitto persistence autosaves every 30 minutes.** A crash loses whatever was queued since the last save. The snapshot is written
  synchronously in the broker's main loop, so at a deep queue it stalls the broker for as long as the write takes. `autosave_interval`
  and `autosave_on_changes` are a durability-versus-I/O decision (ADR-0095's "persistent session store").
- **F4 (#3387). `message_size_limit`** may need ADR-0175 weighed. **Do not file it twice.**
  - Without it, FR-002's bound on the queued payload can be overshot by one message of up to `MQTT_MAX_PAYLOAD`.
  - The queue's memory is bounded only by three things together:
    - FR-002 bounds the payload;
    - FR-001's count, times the per-message overhead (A4), bounds the rest;
    - #3387 bounds the overshoot.

    FR-002 alone does not bound it, and (b)'s unwritten-packet queue falls outside all three.
- **F5 (#3390). deploy: no production mosquitto.conf exists.** The sketch's ConfigMap would carry the dev file, which cannot serve production
  (premise 7). A real conf needs:
  - a TLS listener on 8883;
  - no seeded `password_file`, or a decision about what replaces it;
  - a `log_type` that does not write a line per PUBLISH;
  - the queue settings this spec states.

  Each of these is a decision, and some are security-relevant. Related to #1015 (the chart), but not the same work: #1015 builds
  templates and an image, while this one decides the broker's production configuration.
- **F6. EventIngestion: the sustained drain rate is unmeasured at the rated rate.** File it in either case, because R4 is not a capacity
  measurement. T014 adds R4's figures to the text. If R4's backlog rate is below 1 000/s, the text says that the five-minute queue (spec
  513) turns what used to be drops into lateness of up to five minutes, and asks for the sizing to be revisited once a real figure
  exists. That means either a faster drain or a queue sized to what drains in an acceptable recovery time.
  - **The tool is `IngestThroughputMeasurementTests`.** Since this change it times a deep backlog's drain to completion, instead of
    counting what survived the drop.
  - Its new figures are not comparable with spec 006's or spec 020's (*What this PR claims*). The issue text should say so, so that nobody
    reads a before/after across the change.
- **F7. mosquitto: `max_queued_messages 300000` also caps every client's unwritten-packet queue, and nothing bounds that queue in bytes.**
  See (b) under *What this PR claims*. The text for the coordinator is in the phase-3 report. In short:
  - QoS 0 deliveries to a slow subscriber, or PUBACKs to a publisher that has stopped reading, can hold up to 300 000 packets per client.
  - `max_queued_bytes` does not apply to them.
  - Candidate mitigations, each needing a measurement and some a decision:
    - a broker-wide `memory_limit` sized against the pod. A-3's guard already requires it to cover the queue's floor if set.
    - #3387's size limit.
    - an ACL or plugin rule that keeps QoS 0 subscriptions away from `fab/#`.
  - Not `agent:ready` until one is chosen. Related to #3387 and #3390.
- **Related, not filed**: #3350 (`IngestRetryOptions` is unvalidated), because the window is now coupled to the broker limit (A2).
  mosquitto 2.0.18's double-counted in-flight allowance (premise 3) is upstream behaviour, not ours.
