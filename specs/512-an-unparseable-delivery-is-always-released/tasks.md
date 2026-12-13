# Tasks: An unparseable MQTT delivery is always recorded, then released

**Spec**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Issue**: #3300. No per-task issues.

**Board gate**: on 2026-12-13, `gh issue view 3300 --json projectItems` returned `[]`. Either the issue is not on Project #13 or this
token lacks `read:project`. The orchestrator confirms it, and adds it if missing, before phase 4
(`gh project item-add 13 --owner smartsolutionslab --url <issue-url>`).

**Revision 2** (2026-12-13, after `b9073875`): T001-T008 are done. Phase 2c (T016, T017) is new and runs before the fix, and
T009-T014 now carry the plan's four contracts. See plan *Revision 2*.

**Roles**:

- **backend-engineer** owns the declarations (T001, T016) and the fix (T009-T014).
- **test-writer** owns T002-T007 and T017.
- **test-adversary** owns T008.
- **Phase 5** is the orchestrator's `/verify` (T015).

The change touches EventIngestion Domain and Infrastructure only. There is no contract, migration, AppHost, realm, frontend or e2e change.

**Phase 4a colour: red (behaviour-changing).** D1-D10, U1-U12 and I1-I4 must each be observed failing on the T001 commit, and S1-S2 on
the T016 commit. Nothing else may be applied when they are. Their output is quoted verbatim in the PR.

- A compile error is not the red.
- A test that arrives green is a phase-4 failure: stop and report it, and do not adjust the test.
- This is not a refactor plus a fix. The code that moves serves only the fix.

**Never touched by the engineer**:

- Every test file listed below, the new fakes, and `tests/Integration.Tests/ci-shards/*.filter`.
- `PersistenceLoopHostedService*.cs` (including `Because()`), `IngestRetryOptions.cs`, `IIngestCompletion.cs`, `DeadLetter.cs`,
  `DeadLetterConfiguration.cs`, `DeadLetterDto.cs`, `EventsEndpoints*.cs` and `EventIngestionInfrastructureModule.cs`.
- `src/AppHost/mosquitto/*` (that is #3301).

**Guards that pass unmodified**: plan *Tests*, *Guards that pass unmodified*.

**§IV: leg touched: Event → overlay state**. See the spec header: no added work and no head-of-line time.

Format: `[ID] [P?] [Story] Description`.

- **T001 is foundational** and blocks everything. **T016** blocks T017.
- After T001, the test-writer tasks T002, T003 and T004 own disjoint files and run as `[P]`. T005 is `[P]` with them, but it needs the
  one local stack to *run*.
- The engineer's domain task T009 and infrastructure task T010 own disjoint files and run as `[P]`. T011-T014 run in order.

## Phase 1: Foundational declarations (backend-engineer)

- [x] **T001** [US1, US2] *Declarations only*, so the tests compile against the real names and fail on behaviour. This follows spec
      500's T001. Done in `d827c9d9`. Add:
  - `src/EventIngestion/Domain/DeadLetter/RawPayload.cs`: `public const string Base64Marker = "base64:";` and
    `public static RawPayload FromBody(ReadOnlySpan<byte> body) => throw new NotImplementedException();`
  - `src/EventIngestion/Domain/DeadLetter/DeliveryTopic.cs`: `public const string TruncationMarker = "…";` and
    `public static DeliveryTopic Truncating(string value) => throw new NotImplementedException();`
  - `src/EventIngestion/Domain/DeadLetter/RejectionReason.cs`:
    `public static RejectionReason Truncating(string value) => throw new NotImplementedException();`
  - New `src/EventIngestion/Infrastructure/Ingress/ParseFailureRecorder.cs`: the `UnparseableDelivery` record and the class with its
    primary constructor `(IServiceScopeFactory, IngestRetryOptions, IClock, ILogger)`. `RecordAsync(UnparseableDelivery, IIngestCompletion)`
    and `StopAsync()` throw `NotImplementedException`. `Dispose()` is empty.
  - The subscriber, `Log.cs` and every registration are **untouched**, so the running stack still behaves exactly as `develop` does.
    That is what makes I1-I4 red.
  - `dotnet build -c Release` must be clean. Record the baseline pass counts of `EventIngestion.Domain.Tests`,
    `EventIngestion.Infrastructure.Tests` and `Architecture.Tests`. If anything is already red, stop and report it.
  - Commit: `chore(event-ingestion): declare the dead-letter factories and the parse-failure recorder the tests compile against`
    (precedent `c5f0eefd`). It must build on its own.

## Phase 2: Red first (test-writer; writes tests and fakes only; depends on T001)

- [x] **T002** [P] [US1] New `tests/EventIngestion.Domain.Tests/DeadLetter/StorableDeadLetterValueObjectTests.cs` with D1-D10, exactly as
      plan *Tests* specifies. Expected values are literals (`"base64:CAASBQ=="`, `"base64:wyg="`, `"base64:YWJjAA=="`,
      `"base64:YmFzZTY0OmFiYw=="`, `"…"`, `"a\\u0000b"`), never read from the new constants.
- [x] **T003** [P] [US2] New `tests/EventIngestion.Infrastructure.Tests/ParseFailureRecorderTests.cs` with U1-U10, exactly as plan *Tests*
      specifies. The fakes are nested private classes in that file: `ScriptedDeadLetterRepository`, `RecordingCompletion` (which counts
      `Abandoned` only; S1144), `AdvancingClock` and `TransientDatabaseException : DbException` (named for S3376; revision 1 said
      `TransientDatabaseFailure`). Every wait is a polled
      condition with a 5 s deadline (ADR-0150), and every cross-thread counter uses `Interlocked`/`Volatile` (as `29287670` did for the
      loop fakes).
- [x] **T004** [P] [US1, US2] New `tests/Integration.Tests/EventIngestion/EveryUnparseableDeliveryIsDeadLetteredIntegrationTests.cs` with
      I1-I4, exactly as plan *Tests* specifies. Copy the helpers from `MissingPayloadIsDeadLetteredIntegrationTests` and leave that file
      untouched. I4's constraint is dropped in a `finally`.
- [x] **T005** [P] [US1, US2] Append
      `|FullyQualifiedName~SmartSentinelEye.Integration.Tests.EventIngestion.EveryUnparseableDeliveryIsDeadLetteredIntegrationTests.`
      to the single line of `tests/Integration.Tests/ci-shards/shard-1.filter`. Change nothing else. Without it, `integration-shard-coverage`
      fails.
- [x] **T006** [US1, US2] Run the tests and return the output **verbatim**. Depends on T002-T005.
  - `dotnet test tests/EventIngestion.Domain.Tests tests/EventIngestion.Infrastructure.Tests tests/Architecture.Tests`: D1-D10 and U1-U10
    red on `NotImplementedException`, and every pre-existing test green.
  - Stop any running AppHost, then run
    `dotnet test tests/Integration.Tests --filter "FullyQualifiedName~EveryUnparseableDeliveryIsDeadLetteredIntegrationTests"`. I1-I4
    must be red **because no row appeared**. If no stack can boot locally, say so; I1-I4 are then first observed red in CI on the test
    commit.
- [x] **T007** [US1, US2] Commit T002-T005 alone (`test(event-ingestion): …`). The commit builds, and its red is the evidence. Depends on
      T006. Done in `cafdf748`.

## Phase 2b: Adversary (test-adversary; depends on T007; its tests must then stay unmodified)

- [x] **T008** [P] [US1, US2] Done in `b9073875`. 41 of 42 wrong fixes were caught, and the findings became plan *Revision 2*.
      Hunt for the holes D/U/I miss, in two **new** files:
      `tests/EventIngestion.Domain.Tests/DeadLetter/StorableDeadLetterValueObjectAdversarialTests.cs` and
      `tests/EventIngestion.Infrastructure.Tests/ParseFailureRecorderAdversarialTests.cs`. Copy fakes; do not share them. Targets:
  - **Bounds**: a topic of exactly 256 and of 257 characters; a reason whose NUL escapes push it from under 512 to over; NUL as the only
    byte; a body that is exactly `base64:`; a UTF-8 BOM (kept verbatim); a lone low surrogate at the cut.
  - **Stop races**: many concurrent pending retries plus `StopAsync`; `StopAsync` racing a write that lands (released at most once, never
    after stop returns); `RecordAsync` after `StopAsync`; `StopAsync` twice.
  - **Exceptions**: an exception from the capture factory path; a cancellation that carries some **other** cancelled token (not ours, so
    it is retried).
  - **Escalation**: escalation logged once per delivery, not once per recorder.

  Run them against T007, report red and green per test, and commit (`test(event-ingestion): …`). Any test the planned fix would fail
  goes back to the architect as a plan change; it is not left for the engineer to argue with.

## Phase 2c: Revision 2 (after T008, before the fix)

- [x] **T016** [US1] (backend-engineer) *Declarations only.* In `src/EventIngestion/Infrastructure/Ingress/MqttSubscriberHostedService.cs`,
      add `internal static UnparseableDelivery ToUnparseableDelivery(string topic, ReadOnlyMemory<byte> body, string error) => throw new
      NotImplementedException();` beside `TryParseEnvelope`. Depends on T008.
  - Nothing calls it, so the running subscriber still behaves exactly as `develop` does, and I1-I4 stay red.
  - If the analyzer flags the unused parameters, discard them as T001's `RecordAsync` stub does.
  - `dotnet build -c Release` must be clean.
  - Commit `chore(event-ingestion): declare the unparseable-delivery factory the attribution test compiles against`. It must build on
    its own.
- [x] **T017** [US1, US2] (test-writer) Write the revision-2 tests exactly as plan *Tests* specifies, and nothing else. Depends on
      T016.
  - New `tests/EventIngestion.Infrastructure.Tests/UnparseableDeliveryTests.cs` with **S1-S2**. S1 asserts its precondition (three
    levels after the cut) **before** the fab.
  - Append **U11-U12** to `tests/EventIngestion.Infrastructure.Tests/ParseFailureRecorderTests.cs`, reusing that file's fakes and
    harness. U1-U10 and the fakes stay as committed.
  - Run `dotnet test tests/EventIngestion.Infrastructure.Tests` and return the output **verbatim**. S1-S2 and U11-U12 must be red on
    `NotImplementedException`. Everything else must be as it was after T008. A revision-2 test that arrives green is a stop: report
    it and do not adjust it.
  - Commit `test(event-ingestion): …` alone. It builds, and its red is the evidence.

## Phase 3: Fix (backend-engineer; receives T006's, T008's and T017's output as its brief; may edit none of their files)

**The four contracts in plan *Where the change lives* are requirements, not suggestions**: attempt (step 0), retry (step 2),
lifecycle and concurrency. The concurrency contract has no test that reliably fails when it is broken (survivor R21), so phase 6
reads the code against it.

- [x] **T009** [P] [US1] Domain, per plan *Where the change lives*. Depends on T017.
  - `RawPayload.FromBody`, `DeliveryTopic.Truncating` and `RejectionReason.Truncating` in their three files.
  - Rewrite `RawPayload`'s summary paragraph about `Encoding.UTF8.GetString`, and give the two `Truncating` factories a short why each
    (model them on `StreamError.Truncating`). No spec or issue numbers.
  - D1-D10 and the domain adversary tests go green. `DeadLetterValueObjectTests` stays green and unmodified.
- [x] **T010** [P] [US2] Depends on T017.
  - `src/EventIngestion/Infrastructure/Log.cs`: add the four `[LoggerMessage]` methods with the exact levels and texts in plan
    *Where the change lives*.
  - Implement `ParseFailureRecorder.cs` per plan steps 0-4, the *Lifecycle contract* and the *Concurrency contract*:
    - one scope per attempt, with the `try` around the whole attempt;
    - a landed retry released regardless of the token;
    - retry state in locals;
    - `StopAsync` and `Dispose` each cancel if not already cancelled, and `Dispose` does not wait;
    - the token copied once in the constructor;
    - `ConcurrentDictionary<Task, byte>` for the pending set, with the removal attached after the add.
  - U1-U12 and the recorder adversary tests go green.
- [x] **T011** [US1, US2] `src/EventIngestion/Infrastructure/Ingress/MqttSubscriberHostedService.cs`, per plan. Depends on T009 and T010.
  - Add the `IOptions<IngestRetryOptions>` constructor parameter and the `parseFailures` field.
  - Implement `ToUnparseableDelivery` (T016's stub), with the fab read from the **full** topic. S1-S2 go green.
  - Rewrite the parse-failure branch and `CaptureDeadLetterAsync` so that it builds the record only through `ToUnparseableDelivery`.
    The unattributable log reads `delivery.Fab` and does not parse the fab a second time. Both log lines keep the full topic.
  - Call `parseFailures.StopAsync()` after `await loop` and before disconnecting. In `Dispose`, call `parseFailures.Dispose()` first.
  - Rewrite the two comments to the true why.
  - Leave the comment and field at `:48-50` as they are.
- [x] **T012** [US1, US2] Run `dotnet test tests/EventIngestion.Domain.Tests tests/EventIngestion.Infrastructure.Tests tests/Architecture.Tests`.
      Everything must be green, with every guard and every T002/T003/T008/T017 test unmodified. Then run the integration class from T006: I1-I4
      green (or green in CI). Keep the output for the PR. Depends on T011.
- [x] **T013** [US1, US2] Run the six counterfactuals from plan *Tests* one at a time. Confirm the named tests go red, revert, and re-run
      green. Keep each output for the PR. Depends on T012.
- [x] **T014** [US1, US2] `dotnet build -c Release` must be clean with no new warnings. `dotnet format --verify-no-changes` must pass on
      `src/EventIngestion/Domain` and `src/EventIngestion/Infrastructure`. Domain coverage must stay at or above 90 %. Commit the fix
      (`fix(event-ingestion): …`); it must build on its own. No `--no-verify`, no `Co-Authored-By`. Depends on T013.

## Phase 4: Verify (orchestrator, phase 5)

- [ ] **T015** [US1, US2] `/verify` per plan *Verification*: the unit run, I1-I4 in CI shard 1, and the end-to-end steps if `/verify` takes
      them (a binary delivery listed as base64; a failed write landing after the constraint is dropped, with "recorded after N attempts").
      CI must also show `MissingPayloadIsDeadLetteredIntegrationTests`, `PoisonDeliveryEscapeIntegrationTests`,
      `DeadLetterFabScopingIntegrationTests` and `RestartLosesNothingIntegrationTests` green and unmodified. Depends on T014 and the PR.

## Dependencies

```text
T001 → (T002 ∥ T003 ∥ T004 ∥ T005) → T006 → T007 → T008 → T016 → T017 → (T009 ∥ T010) → T011 → T012 → T013 → T014 → (PR) → T015
```

| Task | Role | Files |
|---|---|---|
| T001 | backend-engineer | `Domain/DeadLetter/{RawPayload,DeliveryTopic,RejectionReason}.cs`, new `Infrastructure/Ingress/ParseFailureRecorder.cs` |
| T002 | test-writer | new `tests/EventIngestion.Domain.Tests/DeadLetter/StorableDeadLetterValueObjectTests.cs` |
| T003 | test-writer | new `tests/EventIngestion.Infrastructure.Tests/ParseFailureRecorderTests.cs` |
| T004 | test-writer | new `tests/Integration.Tests/EventIngestion/EveryUnparseableDeliveryIsDeadLetteredIntegrationTests.cs` |
| T005 | test-writer | `tests/Integration.Tests/ci-shards/shard-1.filter` |
| T008 | test-adversary | two new `*AdversarialTests.cs` (paths in T008) |
| T016 | backend-engineer | `Infrastructure/Ingress/MqttSubscriberHostedService.cs` (one stub member) |
| T017 | test-writer | new `tests/EventIngestion.Infrastructure.Tests/UnparseableDeliveryTests.cs`; `ParseFailureRecorderTests.cs` (U11-U12 appended) |
| T009 | backend-engineer | `Domain/DeadLetter/{RawPayload,DeliveryTopic,RejectionReason}.cs` |
| T010 | backend-engineer | `Infrastructure/Log.cs`, `Infrastructure/Ingress/ParseFailureRecorder.cs` |
| T011 | backend-engineer | `Infrastructure/Ingress/MqttSubscriberHostedService.cs` |
