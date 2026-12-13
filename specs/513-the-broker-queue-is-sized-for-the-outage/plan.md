# Implementation Plan: The broker's queue is sized for the outage ingest rides out

**Spec**: [spec.md](./spec.md) | **Tasks**: [tasks.md](./tasks.md) | **Issue**: #3301 | **Lane**: autonomous (ADR-0144)

## Summary

mosquitto 2.0.18 drops QoS 1 deliveries for event-ingestion once its per-client queue is full, and it still PUBACKs the publisher. With
`max_queued_*` unset, that happens after about 5 s of a storage stall at the rated 1 000 events/s (2 000 in flight plus 3 000 queued),
or about 1 s into a restart (1 000 queued, because an offline client gets no in-flight allowance). Meanwhile the service says it rides out
five minutes. The fix states the bound: `max_queued_messages 300000` (5 minutes at 1 000 ev/s) and `max_queued_bytes 268435456` (256 MiB),
which bounds the queued payload. It bounds neither per-message overhead nor any client's unwritten-packet queue (spec, (b); F7). Past the bound the broker still sheds, as ADR-0175 accepts. Seven
comments that blame the channel, or credit the queue with slowing the plant, are corrected. No .NET behaviour changes.

## Constitution and ADR check

| Rule | Status |
|---|---|
| §IV latency budget | Event → overlay state. **No steady-state effect.** 2.0.18 reads `max_queued_messages` in four places (spec, header). In steady state each takes the same branch at 300 000 as at 1 000:<br>• the queue check is reached only once the 2 000-delivery window is full (`database.c:499-520`);<br>• the unwritten-packet checks (`lib/packet_mosq.c:157`, `database.c:59-75`) bite only while a client's socket is not keeping up, and event-ingestion's is;<br>• `QUOTA_EXCEEDED` (`handle_publish.c:387`) is only on the refused-publish path.<br>Off the steady state, spec (a) and (b) apply. During recovery, loss becomes lateness. Reasoned, not measured. |
| §III bounded contexts | One context's comments, one AppHost config file, the deploy sketch's comments. No `Shared.Contracts`, no cross-context reference. |
| §VI Aspire composition root | The broker is still an AppHost resource with the bind-mounted `mosquitto.conf` (`AppHost.cs:276-286`). No wiring changes. |
| §VII observability | No new instrument. A drop stays visible through mosquitto's NOTICE line and `$SYS` counter. A metric is F1; alerting waits on ADR-0118. |
| ADR-0175 block, don't shed (in ingest) | Kept: `FullMode.Wait`, 5 000 slots, `MaximumCarried`. The broker's accepted shed point is now stated, not inherited. Its Context is stale (premise 6), so an addendum is F2, for a human. |
| ADR-0095 / ADR-0096 | 2.0.18 and MQTT 3.1.1 with `cleanSession=false` are unchanged. The persistent session is what keeps the offline queue (premise 3). |
| ADR-0103 Aspire-only integration | The new integration fact runs on the existing `AspireFixture` collection. No Testcontainers. |
| ADR-0139 / §Testing | **Behaviour-changing: red.** The comment-only C# edits are behaviour-preserving, and their covering tests (FR-007) must pass unmodified. |
| ADR-0084 / CLAUDE.md comments | Short why, pointing at ADR-0175 where useful. No spec, FR or issue numbers in source. |
| New ADR needed? | **No.** It is a sizing parameter, with spec 020 R1 as the precedent. Stop condition: an unbounded or "never drop" answer, which this is not. |

## The numbers

| Quantity | Value | Source |
|---|---|---|
| Rated sustained rate per broker | 1 000 events/s | spec 006 NFR-002; per deployment since ADR-0159; spec 020 plan "~1k events/s nominal" (A1) |
| Outage window | 300 s | `IngestRetryOptions.MaximumRetryWindow` default (`IngestRetryOptions.cs:31`) (A2) |
| `max_queued_messages` | **300 000** | 300 s × 1 000/s. An offline subscriber gets the queue only, so the in-flight window is not subtracted. |
| Covers | SC-001's 60 s 5×; NFR-003's 30-s burst (≤ 180 000 with no drain); a restart of ≤ 5 min (NFR-005) | |
| `max_queued_bytes` | **268 435 456** (256 MiB) | About 895 B per message at the full count, against a 512 B guard floor (A3); `atoi`-safe (< 2³¹-1) |
| Memory at both bounds | ≥ 319 MB **floor** (256 MiB + 300 000 × 168 B, raw LP64 struct sizes); ~390 MB realistic (about 0.4 KB per message, estimated, not measured) | A4. Under the sketch's 512 Mi, excluding FR-002's one-message overshoot and (b). Production sizing is #3390's. |
| `max_inflight_messages` | 2 000, unchanged | spec 020 R1 |
| Old effective bound | 5 000 connected / 1 000 offline | premise 3 |
| Sustained drain rate | **unmeasured** above spec 020's 398/s floor | Holding is sized here; draining is not (spec, *What this PR claims*). R4 records one local figure (SC-007). F6, measured with `IngestThroughputMeasurementTests`. That test now times a queued backlog instead of counting what survived the drop, so its figures are not comparable across this change. |

## Where the change lives

### 1. `src/AppHost/mosquitto/mosquitto.conf` (infra-engineer)

Rewrite the block at `:46-59` as three settings, each with a short why and nothing else. The header block (`:1-27`) is not touched.

- **`max_inflight_messages 2000`**: what event-ingestion may hold unacknowledged. Acknowledgement waits for storage, so this caps ingest
  throughput. `0` would move an unbounded buffer into the broker. Drop the "FR-013 relies on this queue depth to slow the plant floor"
  sentence; it is false (premise 4).
- **`max_queued_messages 300000`**: what the broker holds for event-ingestion beyond that window, through a stall or a restart. It is five
  minutes at 1 000 events/s, the outage `IngestRetryOptions.MaximumRetryWindow` rides out in-process. Change the two together.
  - It is global and counted per client.
  - mosquitto also uses it to cap every client's unwritten packets (`lib/packet_mosq.c:157`). That is spec (a) and (b), and F7.
- **`max_queued_bytes 268435456`**: **a bound on the queued payload, not on the queue's memory.**
  - It counts `payloadlen` only (`database.c:165-178`).
  - It is checked before an insert, so the message that crosses it still goes in.
  - It does not reach the unwritten-packet queue.
  - It is needed because the count alone bounds nothing in bytes.
  - Written as a plain integer, because mosquitto reads this value with `atoi` and a suffix would be silently cut off.

  *Committed in `ecc61d50` as "The same queue's memory bound", which overclaims; T017 corrects the comment.*
- One closing line: past either limit mosquitto drops further deliveries for the client, **still acknowledges the publisher**, logs once
  per connection and counts the drops in `$SYS/broker/publish/messages/dropped`. Nothing here slows the plant floor. ADR-0175 accepts the
  shed here.

### 2. `deploy/helm/mosquitto/values.yaml` and `README.md` (infra-engineer)

Comments only, no value changes, and no production conf (FR-005; F5 carries it). The dev `mosquitto.conf` is not a production conf:
plaintext 1883, the seeded `password_file`, `log_type all`. So the requirement is that the *settings* reach production, not the file.

- **`values.yaml`**: one comment line on `resources.limits.memory`, saying it must hold `max_queued_bytes` plus about 0.4 KB per
  `max_queued_messages`, and pointing at `src/AppHost/mosquitto/mosquitto.conf` for both.
- **`README.md`**, under *What a real chart would still need*: one bullet saying that the production conf the ConfigMap wraps, which does
  not exist yet, must carry the dev conf's `max_inflight_messages`, `max_queued_messages` and `max_queued_bytes` at the same values, and
  that the memory limit is sized to them. The bullet does not tell anyone to ship the dev file.

### 3. Comments in EventIngestion (backend-engineer; behaviour-preserving)

What each should say once corrected. These are guidance, not text to paste:

| File | Lines | Corrected sense |
|---|---|---|
| `Application/Ingress/BoundedIngestChannel.cs` | 7-14 | `FullMode.Wait` (ADR-0175) is a **backstop, not the brake**. The MQTT handler is the only writer and the channel holds only unacknowledged deliveries, so the broker's 2 000-delivery in-flight window stops deliveries long before 5 000 slots fill. Keep the single-reader paragraph (`:16-21`) as it is. |
| `Application/Ingress/IIngestChannel.cs` | 8-12 | `WriteAsync` blocks on a full channel (ADR-0175). The broker's in-flight window normally stops deliveries first. |
| `Infrastructure/Ingress/MqttSubscriberHostedService.cs` | 23-28 | Nothing is acknowledged until stored, so the in-flight window bounds what this process holds. Beyond it the broker queues for us up to `mosquitto.conf`'s limits, then drops. |
| same | 153-156 | May block only on a full channel, which the in-flight window normally prevents. |
| `Infrastructure/Ingress/PersistenceLoopHostedService.cs` | 61-68 | `MaximumCarried`: half the broker's in-flight window, so the other half keeps healthy arrivals flowing past what is failing. Past it the window fills and the broker queues; **the plant is not slowed**. Replace "A fifth of the channel". |
| `Application/Ingress/IngestChannelSaturation.cs` | 28-35 | A stall does not fill the channel. Depth stays flat at roughly the in-flight window less what the loop carries (about 800-1 000, or up to 2 000 if the loop is dead), never near 5 000. "Stuck" is time since the last write climbing **with deliveries still in the channel**. "Quiet" is the same climb with an empty channel. |
| `Application/Ingress/IngestRetryOptions.cs` | 25-31 | Add one line: `mosquitto.conf`'s `max_queued_messages` holds this window at the rated rate, so change both together. |

`tests/EventIngestion.Application.Tests/Ingress/BoundedIngestChannelTests.cs:108-110` gets the same correction, made by the
**test-writer** so that no engineer edits a test file. Only the comment changes; the assertions do not.

**Contention.** Spec 512 (#3300, branch `fix/3300-unparseable-mqtt-message-acked`, not yet on the remote) rewrites
`MqttSubscriberHostedService.cs` (84 changed lines) but leaves both comment blocks above in place (checked in `.claude/worktrees/3300`). Whichever
lands second rebases. If #3300 has merged by phase 4b, re-locate the two blocks by text, not by line number.

## Tests

**Colour: red** (behaviour-changing: the broker keeps deliveries it used to drop).

### R1-R3: `tests/Architecture.Tests/MosquittoQueueLimitTests.cs` (new; test-writer)

This follows `MqttPublishGrantTests`: it reads repository files via `RepositorySource.Root()`, with no Docker. It parses `mosquitto.conf`
the way mosquitto does. It skips blank lines and lines starting with `#`, takes the first token as the option and the second as the value,
and lets the **last occurrence win**. Values are parsed strictly (`int.TryParse` with `NumberStyles.None`, invariant culture), so a suffix,
a sign or anything above `int.MaxValue` fails. mosquitto, by contrast, would read the suffixed value as its leading digits, and would clamp
anything `atoi` makes negative to 0, meaning unlimited, with no error (`conf.c:1694`, `:1698`). Constants carry a one-line why:
`RatedEventsPerSecond = 1_000`, `AverageBodyBytes = 512` and `PerMessageFloorBytes = 168`. **168 B is a floor**: the raw LP64 struct
sizes. The realistic figure is about 0.4 KB (A4), so R3 catches gross mis-sizing only. Sizing a production broker is #3390's job. The window comes from
`new IngestRetryOptions().MaximumRetryWindow`, because Architecture.Tests already references EventIngestion.Application.

- **R1** `The_broker_queue_holds_the_ingest_retry_window_at_the_rated_rate`: `max_queued_messages` is present, non-zero, and at least
  window seconds × rate. **Red on `develop`**: it is unset, so 2.0.18's default of 1 000 applies.
- **R2** `The_broker_queue_has_a_byte_bound_the_count_reaches_first`: `max_queued_bytes` is present, non-zero, strictly an integer, and
  at least `max_queued_messages × AverageBodyBytes`. **Red**: it is unset, which means no byte bound at all.
- **R3** `The_deploy_sketch_gives_the_broker_memory_for_its_full_queue`: `deploy/helm/mosquitto/values.yaml` `resources.limits.memory`
  (a line scan of the `resources:` → `limits:` → `memory:` lines, `Mi`/`Gi`) is at least
  `max_queued_bytes + max_queued_messages × PerMessageFloorBytes`. **Red**: the byte bound is unset, so the queue's memory is unbounded
  and no limit holds it. The failure message says so rather than computing with 0.

Each failure message names the file, the option, mosquitto 2.0.18's default and the arithmetic, so the red quote in the PR explains
itself.

### R4: `OutageRecoveryIntegrationTests` gains one fact (test-writer)

`An_outage_that_outlasts_the_brokers_default_queue_still_loses_no_event`, in
`tests/Integration.Tests/EventIngestion/OutageRecoveryIntegrationTests.cs`. It reuses the class's helpers: `DropStorageAsync` and
`RestoreStorageAsync` in `try`/`finally`, `PublishAsync`, `CountAsync` and `WaitForAsync`. It publishes **8 000** events to
`fab/hamburg/plc/dev-1` while storage is dropped, asserts that none are stored during the stall (after the same 8 s settle), restores,
waits up to 180 s, and asserts `total == 8 000` and `distinct == total`. **Red on `develop`**: about 5 000 stored (premise 3).
**Green after**: all 8 000. **No new class, so no `ci-shards` line**: the class is already in `shard-4.filter`. It adds about 45-60 s to
shard 4. The existing 20-event fact stays unmodified. Committed red as `9c1bf80d`.

**R4 reports its drain (SC-007; test-writer, T016).** This adds output, not an assertion. After `WaitForAsync`, and **before** the
`ShouldBe` lines, so that the red run reports too, R4 reads the kind's `ingested_at` values in order and writes two lines:
- `drain: N rows in S s = R events/s` (first stored row to last);
- `backlog drain: rows 2001..N in S s = R events/s` (past the 2 000-delivery window: what the broker held in its queue). It prints `n/a`
  when N ≤ 2 000.

`ingested_at` is stamped at the store attempt that succeeds (`Event.cs:57,66`), so the span is commit time, not publish time. The red
reason must not change, so the test-writer re-runs R4 red and quotes it again. The figure is one local observation and gates nothing
(spec, *What this PR claims*).

### Adversary (test-adversary)

- **A-1** `An_ingest_restart_longer_than_the_brokers_default_offline_queue_loses_no_event`, in the existing
  `tests/Integration.Tests/EventIngestion/RestartLosesNothingIntegrationTests.cs` (category `Disruptive`, so CI excludes it and it needs
  no shard line). Stop `event-ingestion` through Aspire and wait until it is stopped. **Only then** publish 3 000 to `fab/munich/plc/station-4`, then
  start it again and wait for the count. Publishing only after the stop sidesteps a pre-existing defect: deliveries MQTTnet dispatches
  after the handler is detached are auto-acknowledged (spec 512, *Out of scope*). Keep the class's "leave it running whatever happens"
  net, with a start in `finally`. **Red on `develop`**: about 1 000 of 3 000. **Green after**: 3 000. Local only, like the class's
  existing fact; the result goes in the PR.
- **A-2** Mutation probes of R1-R3, run and reverted, **not committed** unless one exposes a gap. Each must turn a guard red:
  `max_queued_bytes 256MB`; a second `max_queued_messages 1000` line after the real one; the real line commented out; `max_queued_messages 0`;
  `memory: 256Mi` in the sketch. If a probe stays green, the adversary adds the missing case to R1-R3's file and reports it.
- **A-3** Two guards the adversary adds to `MosquittoQueueLimitTests.cs`. They are committed, and must then stay unmodified.
  - **`memory` is stated once in the sketch.** R3's line scan reads one `resources.limits.memory`. A second `memory:` under `limits`, or a
    YAML duplicate that a real chart would resolve differently, would let R3 read a value Helm never uses.
  - **`memory_limit` is unset, or at least `max_queued_bytes`.** mosquitto's global heap cap is compiled into this build
    (`WITH_MEMORY_TRACKING`, `config.mk:49`). Set below the queue's bound, it would refuse allocations first: the receiving client
    is disconnected and the message dropped (`mosquitto.conf.5`). That is a shed the queue limits never reach.

  Both are green today (neither line exists), so they are guards rather than red tests, and they stay green after T009.
- **A-4** (test-writer, added after phase 6): `The_broker_keeps_a_finite_in_flight_window_the_queue_can_stand_behind`, in the same file.
  - It requires `max_inflight_messages` to be present and in **1..65534**, and `max_queued_messages` to be no smaller.
  - The range matters because 2.0.18 reads both 0 and 65535 as unlimited (`conf.c:1669-1677`).
  - With no in-flight cap and no `max_inflight_bytes`, `db__ready_for_flight` admits every delivery (`database.c:50-52`). So
    `db__ready_for_queue` is never reached:
    - neither queue limit governs the QoS 1 backlog;
    - `max_queued_bytes` never applies;
    - the only bound left is `packet__queue`'s count, with no byte bound ((b)).
  - Green before and after, so it is a guard, not a red test.

### Guards that must not move (FR-007)

`OutageRecoveryIntegrationTests`' existing fact, `BoundedIngestChannelTests` (every assertion), `MqttResubscribeAfterBrokerOutageIntegrationTests`,
`PoisonDeliveryEscapeIntegrationTests`, `MqttPublishGrantTests` and `LogTailCoverageTests`. `LogTailCoverageTests` matters because the new
fact must not call `RecentLogs("mosquitto")`: that container is not tailed.

**Where each is observed.** They do not all run in the same place, so evidence is claimed where it was taken:
- `BoundedIngestChannelTests`, `MqttPublishGrantTests` and `LogTailCoverageTests` are unit and architecture tests. They run locally at
  T012 and in CI.
- `OutageRecoveryIntegrationTests` runs in CI `shard-4`, and locally at T012.
- `PoisonDeliveryEscapeIntegrationTests` runs in CI `shard-3`. It is not run at T012, so its evidence is the PR's CI run (T014).
- `MqttResubscribeAfterBrokerOutageIntegrationTests` is `Disruptive`, so CI excludes it and only a local run at phase 5 (T014) observes it.

## Verification (phase 5)

**The persistent dev stack keeps the old limits.**
- With the persistent lane on, the mosquitto container is reused across AppHost runs (`ContainerLifetime.Persistent`,
  `DeveloperLanePersistence.cs:81-91`).
- mosquitto reads these three options **only at start**. A `SIGHUP` (`docker kill -s HUP`) does **not** apply them: a reload copies a
  fixed list of options, and none of the three is on it (`conf.c:529-593`, applied at `:635`).
- So a developer's running broker keeps 1 000 and no byte bound until the container itself restarts (`docker restart <mosquitto
  container>`), and a by-hand check on it would show the old behaviour.
- Before any step below that uses a persistent stack, restart the container and confirm the log shows a fresh start.

1. `dotnet test tests/Architecture.Tests --filter FullyQualifiedName~MosquittoQueueLimitTests`: green.
2. `dotnet test tests/Integration.Tests --filter FullyQualifiedName~OutageRecoveryIntegrationTests`: both facts green.
3. Locally: A-1 green.
4. **SC-004 counterfactual**: set `max_queued_messages 1000`, re-run R4 (red, about 5 000), revert.
5. **SC-005**: during the red run in step 4, `docker logs <mosquitto container> 2>&1 | grep "being dropped"` shows
   `Outgoing messages are being dropped for client event-ingestion.`, which shows the broker was the dropper. It is absent from step 2's
   green run.
6. The mosquitto resource's console log at boot shows no `Error:` line (an unknown option name would refuse to start).
7. §IV note for the PR: as the spec header says, no steady-state change. It is reasoned from the four reads of `max_queued_messages`
   (`database.c:59-75`, `:100-135` via `:499-520`, `lib/packet_mosq.c:157`, `handle_publish.c:387`), not measured. The note also quotes
   spec (a) and (b).
8. **SC-007**: quote R4's two drain lines from step 2's green run, with the machine and OS. In the PR, state what they are: one
   topic, one fab, a 6 000-event backlog, an observation. Then put them in F6's text. A backlog rate below 1 000/s goes into F6 as the
   reason to revisit the sizing. Nothing is resized in this PR.
9. **FR-007's integration guards** (see *Where each is observed*): run `MqttResubscribeAfterBrokerOutageIntegrationTests` locally (it
   is `Disruptive`), and cite the CI run for `PoisonDeliveryEscapeIntegrationTests` (`shard-3`). Each must be green and unmodified.

## Risks

- **Bigger crash loss.** A broker crash now loses up to five minutes of queue instead of about 5 s. Without a byte bound an OOM kill would
  make this likely.
  - FR-002 bounds the queued payload. Together with the count's overhead and #3387 that bounds the queue, but not (b).
  - Durable queueing is F3 (#3386).
- **A new per-client exposure ((b), F7).** Each client's unwritten-packet queue may now reach 300 000 packets, with no byte bound. It is
  reachable through QoS 0 deliveries to a slow subscriber, or through a publisher that stops reading its PUBACKs. Accepted here and
  recorded, not fixed.
- **Autosave stall.** The 30-minute snapshot is written synchronously. At a deep queue (≥ 300 MB) it can pause the broker for seconds.
  It happens only while a backlog exists (F3).
- **Stale events after a long stall.** Downstream consumers receive events up to five minutes old during the drain. This already
  happens in kind for the 5 000 held today; overlays age labels (ADR-0129). Not changed here.
- **A drain slower than arrivals.** If sustained drain *d* ≤ the rated 1 000/s, the deeper queue turns drops after about 5 s into
  lateness of up to five minutes, and drops only after that. Even with *d* > *a*, recovery from a stall of length *T* takes
  *T·a/(d−a)*, during which new events sit outside §IV's leg. Unmeasured; R4 records one observation; F6.
- **Production does not get these limits by itself.** There is no production conf (F5, #3390); FR-005 states the requirement only.
- **Coupled values in two places.** The retry window is configurable per deployment and the broker limit is a file. A2; #3350.
- **The guard binds a sketch.** R3 reads an unbuilt chart's values (#1015). It is the only stated memory envelope, so it guards the
  relation and not a deployment.
