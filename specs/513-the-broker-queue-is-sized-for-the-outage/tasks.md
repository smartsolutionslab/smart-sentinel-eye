# Tasks: The broker's queue is sized for the outage ingest rides out

**Spec**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Issue**: #3301. No per-task issues. The board gate (the issue on
Project #13) rests on the orchestrator's selection from the board. It was **not** re-read here, because this agent's token lacks
`read:project`, and `gh issue view 3301 --json projectItems` returned an empty list.

**Engineers**: infra-engineer (`src/AppHost/mosquitto/mosquitto.conf`, `deploy/helm/mosquitto/*`) and backend-engineer (EventIngestion
comments only). No contract, migration, frontend, e2e or AppHost C# change.

**Phase 4a colour: red (behaviour-changing).** T003 must show R1-R3 failing and T004 must show R4 failing on the **unchanged**
configuration, for the reasons in plan *Tests*, quoted verbatim in the PR. A red test that arrives green is a phase-4 failure: stop and
report it, do not adjust it. The C# comment edits are behaviour-preserving; FR-007's tests are their characterisation and must pass
unmodified.

**Never touched**: `src/EventIngestion/**` code (comments only, and only the lines plan §3 lists), `src/AppHost/AppHost.cs`,
`src/AppHost/mosquitto/acl.txt`, `src/AppHost/mosquitto/Dockerfile`, `tests/Integration.Tests/Fixtures/AspireFixture.cs` (the mosquitto
container stays untailed), `tests/Integration.Tests/ci-shards/*` (no new Integration.Tests class), and `docs/adr/**` (the lane writes no
ADR; F2 is a human's).

**§IV**: Event → overlay state. No steady-state effect, reasoned (spec header). Cite it in the PR.

Format: `[ID] [P?] [Story] Description`. One story. No foundational work. Each `[P]` group owns disjoint files.

## Phase 1: Baseline

- [ ] **T001** [US1] On the branch with a clean tree, run `dotnet test tests/Architecture.Tests` and
      `dotnet test tests/EventIngestion.Application.Tests`, and record the pass counts. If anything is already red, stop and report it.

## Phase 2: Red first (test-writer; tests and test comments only)

- [x] **T002** [P] [US1] `tests/EventIngestion.Application.Tests/Ingress/BoundedIngestChannelTests.cs:108-110`: correct the comment only
      (plan §3, last paragraph). No assertion changes. Re-run that project: green, with the same count as T001. Depends on T001.
      *Done in `9c1bf80d`.*
- [x] **T003** [P] [US1] Create `tests/Architecture.Tests/MosquittoQueueLimitTests.cs` with R1, R2 and R3 exactly as plan *Tests*
      specifies: strict parse, last occurrence wins, the window from `IngestRetryOptions`, and self-explaining failure messages. Run
      `dotnet test tests/Architecture.Tests --filter FullyQualifiedName~MosquittoQueueLimitTests` and capture the **verbatim output**: all
      three red because the limits are unset. A compile error or a file-not-found is not the red. Depends on T001. *Done in `9c1bf80d`.*
- [x] **T004** [P] [US1] In `tests/Integration.Tests/EventIngestion/OutageRecoveryIntegrationTests.cs`, add the R4 fact
      (`An_outage_that_outlasts_the_brokers_default_queue_still_loses_no_event`): 8 000 events, the class's existing helpers, restore in
      `finally`, wait up to 180 s, then `total == 8 000` and `distinct == total`. The existing fact stays byte-identical. Run it on the
      Aspire stack (Docker) and capture the **verbatim output**: red with about 5 000 stored. Do not call `RecentLogs("mosquitto")`
      (`LogTailCoverageTests`). Depends on T001. *Done in `9c1bf80d`.*
- [x] **T005** [US1] Commit the tests, separately from any fix: `test(event-ingestion): …`. The commit builds, and its red is the
      evidence. No `--no-verify`, no `Co-Authored-By`. Depends on T002-T004. *Committed as `9c1bf80d` (R1-R4 and the T002 comment). The
      red output is quoted in the PR.*
- [x] **T016** [P] [US1] **test-writer**, added in revision 2: R4 reports its drain (plan *R4 reports its drain*, SC-007). In
      `OutageRecoveryIntegrationTests.cs`, after `WaitForAsync` and before the `ShouldBe` lines, read the kind's `ingested_at` in order and
      write two lines:
      - `drain: …` (first row to last);
      - `backlog drain: …` (rows 2001..N, or `n/a`).

      This adds output only. No assertion changes, and the existing 20-event fact stays byte-identical. Re-run R4 on the unchanged config:
      still red for the same reason, and now with drain lines. Quote it. Commit as
      `test(event-ingestion): R4 reports how fast the backlog drains`. Depends on T005. *Committed as `2a2d1347`.*

## Phase 2b: Adversary (test-adversary; its committed tests must then stay unmodified)

- [x] **T006** [P] [US1] A-1: in `tests/Integration.Tests/EventIngestion/RestartLosesNothingIntegrationTests.cs` (category `Disruptive`),
      add `An_ingest_restart_longer_than_the_brokers_default_offline_queue_loses_no_event`. Stop `event-ingestion` and wait until it is stopped,
      **then** publish 3 000, start it, and count. Start again in `finally`. Run locally: red with about 1 000 stored. Quote the output.
      Depends on T005. *Committed in `f22b284e`.*
- [x] **T007** [P] [US1] A-2: run the five mutation probes against R1-R3 (plan *Adversary*), reverting each one. Every probe must turn a
      guard red. If one stays green, add the missing case to `MosquittoQueueLimitTests.cs`, show it red under that probe, and report it.
      Leave no mutation behind: `git diff -- src deploy` is empty afterwards. Then A-3: add the two guards to
      `MosquittoQueueLimitTests.cs` (plan *Adversary* A-3):
      - `memory` is stated once under the sketch's `resources.limits`;
      - `memory_limit` in `mosquitto.conf` is unset, or at least `max_queued_bytes`.

      Both are green today and after T009. For each one, show it red under a matching mutation, then revert. Depends on T005.
      *A-3's two guards committed in `f22b284e`
      (`The_deploy_sketch_states_the_brokers_memory_limit_exactly_once`, `The_brokers_own_memory_limit_leaves_room_for_its_full_queue`).*
- [x] **T008** [US1] Commit the adversary's tests (`test(event-ingestion): …`). Depends on T006 and T007. *Committed as `f22b284e`.*

## Phase 3: Fix (engineers; brief = T003/T004/T006/T016 output; may edit no test file)

- [x] **T009** [P] [US1] **infra-engineer**: `src/AppHost/mosquitto/mosquitto.conf`. Rewrite `:46-59` into the three settings and the
      closing line described in plan §1: `max_inflight_messages 2000` unchanged, `max_queued_messages 300000` and
      `max_queued_bytes 268435456` as plain integers. Do not add `memory_limit` (A-3). Short whys only, with no spec or issue numbers.
      Depends on T008 and T016.
- [x] **T010** [P] [US1] **infra-engineer**: comments only, per plan §2 and FR-005.
      - `deploy/helm/mosquitto/values.yaml`: one comment on `resources.limits.memory`. Keep a single `memory:` under `limits` (A-3).
      - `deploy/helm/mosquitto/README.md`: one bullet under *What a real chart would still need*. The production conf the ConfigMap wraps
        must carry the three queue settings at the dev conf's values. Do **not** say "ship the dev `mosquitto.conf`": it listens in
        plaintext and seeds dev passwords.

      No value changes and no new conf file. Depends on T008 and T016.
- [x] **T011** [P] [US1] **backend-engineer**: the comment corrections in plan §3's table, in `BoundedIngestChannel.cs`,
      `IIngestChannel.cs`, `MqttSubscriberHostedService.cs` (two blocks), `PersistenceLoopHostedService.cs`, `IngestChannelSaturation.cs`
      and `IngestRetryOptions.cs`. Comments only: `git diff` shows no line outside a comment. If #3300 has merged, rebase first and find the
      blocks by text. Depends on T008 and T016.
- [x] **T012** [US1] Run:
      - R1-R3 and A-3's guards: green;
      - R4: green;
      - A-1 locally: green;
      - FR-007's unit and architecture tests: green and unmodified. These are `BoundedIngestChannelTests`, `MqttPublishGrantTests` and
        `LogTailCoverageTests`; `OutageRecoveryIntegrationTests`' existing fact is covered by the R4 run above;
      - `dotnet build -c Release`: clean, no new warnings;
      - `dotnet format --verify-no-changes` on the touched projects.

      **Record R4's two drain lines from the green run, with machine and OS** (SC-007). Keep all outputs for the PR. Depends on T009-T011.

      *Corrected after phase 6:* T012's tick does **not** cover `MqttResubscribeAfterBrokerOutageIntegrationTests` or
      `PoisonDeliveryEscapeIntegrationTests`. Its evidence shows neither, and earlier wording claimed them. They moved to T014 (plan
      *Where each is observed*).
- [x] **T013** [US1] Commit, each commit building on its own: `fix(apphost): …` (T009 and T010) and `docs(event-ingestion): …` (T011).
      No `--no-verify`, no `Co-Authored-By`. Depends on T012.

- [x] **T017** [US1] **infra-engineer**, added after phase 6. In `src/AppHost/mosquitto/mosquitto.conf`, change the comment on
      `max_queued_bytes` and no other line.
      - Today it reads "The same queue's memory bound. The count alone does not bound memory", which overclaims.
      - The corrected sense: a bound on the queued payload, checked before each insert, so the message that crosses it still goes in.
        Per-message overhead is not counted.
      - The atoi sentence stays.

      No value changes. R1-R3 and the A-3/A-4 guards stay green. Commit as `docs(apphost): …`. Depends on T013.

## Phase 4: Verify

- [x] **T014** [US1] Phase 5 per plan *Verification*, steps 1-9.
      - That includes the SC-004 counterfactual, the SC-005 broker-log evidence (the `being dropped` line present in the red run, absent in
        the green one) and the **SC-007 drain figures**.
      - It also includes FR-007's two integration guards (step 9): `MqttResubscribeAfterBrokerOutageIntegrationTests` run locally, because
        it is `Disruptive` and CI excludes it, and `PoisonDeliveryEscapeIntegrationTests` cited from the PR's CI `shard-3`.
      - On a persistent dev stack, `docker restart` the mosquitto container first. A `SIGHUP` does not apply the queue options (plan
        *Verification*).

      Write the verification note with:
      - the §IV statement;
      - the spec's *What this PR claims, and what it does not*, verbatim in substance, so that the drain figure is reported as an
        observation and nothing is claimed about recovery time.

      CI's shard 4 must show `OutageRecoveryIntegrationTests` (both facts) green. CI's own R4 output also carries drain lines; quote them
      as a second observation, labelled as a shared runner. Depends on T013 and the PR.

      *Observed locally at `a799f06b` on the fixture's ephemeral stack, so no persistent-stack restart applied:*
      - *with `max_queued_messages 1000`, R4 was red at `5000L`, and the broker logged `being dropped` once;*
      - *on the branch's conf, R4 was green with neither, and no boot logged `Error:`;*
      - *`MqttResubscribeAfterBrokerOutageIntegrationTests` was green and unmodified.*

      *The CI citations (shard-3, and shard-4 with its drain lines) were still pending: the PR's CI had not yet started its integration
      shards. The note goes on the PR.*
- [ ] **T015** [US1] The lane coordinator files these follow-ups from spec *Out of scope* and links them in the PR:
      - F1;
      - F2, labelled for a human and **not** `agent:ready`;
      - F3;
      - F5;
      - F6, with T012's and T014's drain figures in the text. A backlog rate below 1 000/s is stated as the reason to revisit the sizing.
        The text names `IngestThroughputMeasurementTests` as the tool, and says its figures are not comparable across this change;
      - F7 (new after phase 6), **not** `agent:ready`.

      F1 (#3385), F2 (#3384), F3 (#3386) and F5 (#3390) are filed. F4 is #3387; do not file it twice. F6 and F7 remain. Depends on T014.

## Dependencies

T001 → (T002 ∥ T003 ∥ T004) → T005 → (T006 ∥ T007 ∥ T016) → T008 → (T009 ∥ T010 ∥ T011) → T012 → T013 → T017 → (PR) → T014 → T015.

Parallel groups own disjoint files:
- T002, T003 and T004 touch three different test files.
- T006 touches `RestartLosesNothingIntegrationTests.cs`.
- T007 touches `MosquittoQueueLimitTests.cs` (A-3, plus any gap a probe finds).
- T016 touches `OutageRecoveryIntegrationTests.cs`.
- T009, T010 and T011 touch the conf, the deploy sketch, and EventIngestion's sources respectively.

T016 is the test-writer's and lands before any fix, so the engineers' brief includes it and they never touch R4.
