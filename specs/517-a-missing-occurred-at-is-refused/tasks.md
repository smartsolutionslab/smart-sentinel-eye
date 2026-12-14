# Tasks: A missing `occurredAt` is refused at the door

**Spec**: [spec.md](./spec.md) | **Plan**: [plan.md](./plan.md) | **Issue**: #3319. No per-task issues.

**Board gate**: on 2026-12-14 this session's token lacked `read:project`, so `gh project item-list 13` refused and
`gh issue view 3319 --json projectItems` returned `[]`. Neither shows whether the issue is on Project #13. The orchestrator confirms it,
and adds it if missing, before phase 4 (`gh project item-add 13 --owner smartsolutionslab --url <issue-url>`).

**Roles**:

- **orchestrator** owns T001 and T008 (phase 5, `/verify`).
- **test-writer** owns T002-T004. Writes tests only, runs them, returns verbatim output.
- **backend-engineer** owns T005-T007. Receives T004's output as its brief.

The change touches EventIngestion Infrastructure and Api only. No domain, contract, migration, AppHost, realm, frontend, e2e or
`tests/Integration.Tests` change, so no shard-filter line.

**Phase 4a colour: red (behaviour-changing).** R1-R4 must each be observed failing on the T002/T003 commit, for the cause plan *Tests*
states per test, and the output is quoted verbatim in the PR.

- A compile error is not the red. All four send JSON text and compile against `develop` as it is.
- A red test that arrives green is a phase-4 failure: stop and report it, do not adjust the test.
- G1, G2 and the four existing guard files are the other colour: green on the red commit and green, **unmodified**, after the fix. An
  assertion that has to be edited means the behaviour moved: stop and report.

**Never touched by the engineer**: every test file below, and
`tests/Architecture.Tests/EventIngestEndpointCharacterisationTests.cs`,
`tests/EventIngestion.Infrastructure.Tests/MqttEnvelopeRefusalCharacterisationTests.cs`,
`tests/Architecture.Tests/EventIngestionRouteTableCharacterisationTests.cs`, `.specify/memory/constitution.md`, `docs/adr/`.

## Phase 1: Gate (orchestrator)

- [ ] **T001** Confirm #3319 is on Project #13 (`--limit 2000`); add it if not. No files.

## Phase 2: Red first (test-writer; writes tests only)

- [x] **T002 [P] [US1]** Extend `tests/EventIngestion.Infrastructure.Tests/MqttEnvelopeParsingTests.cs` with R1, G1 and G2 exactly as
  plan *Tests* specifies (names, bodies, assertions). Reuse the file's `Topic` and `Encode`. No other file.
- [x] **T003 [P] [US2]** Create `tests/Architecture.Tests/ManualIngestRequiresOccurredAtTests.cs` with R2, R3 and R4 exactly as plan
  *Tests* specifies, on `EventIngestionEndpointHost`. Copy the `Caller`/`Header` helpers; do not edit
  `EventIngestEndpointCharacterisationTests.cs` or `EventIngestionEndpointHost.cs`. No other file.
- [x] **T004** *(after T002, T003)* Commit T002 and T003 together as one red commit
  (`test(event-ingestion): a missing occurredAt must be refused (red)`). Run, on that commit:
  `dotnet test tests/EventIngestion.Infrastructure.Tests --filter "FullyQualifiedName~MqttEnvelope"` and
  `dotnet test tests/Architecture.Tests --filter "FullyQualifiedName~ManualIngestRequiresOccurredAt|FullyQualifiedName~EventIngestEndpointCharacterisation|FullyQualifiedName~EventIngestionRouteTableCharacterisation"`.
  Return the verbatim output: R1-R4 red for the stated causes, G1, G2 and every existing fact green. This output is the engineer's
  brief and goes into the PR body.

## Phase 3: Fix (backend-engineer; may edit none of the test files)

- [x] **T005 [P] [US1]** `src/EventIngestion/Infrastructure/Ingress/MqttIngressPayload.cs` and
  `src/EventIngestion/Infrastructure/Ingress/MqttSubscriberHostedService.cs` (`ToEnvelope` only): plan *Where the change lives*, items 1
  and 2. The message text is exact; no `paramName`.
- [x] **T006 [P] [US2]** `src/EventIngestion/Api/Requests/IngestManualEventRequest.cs` and
  `src/EventIngestion/Api/EventsEndpoints.Writes.cs` (`ManualEnvelope` only): plan items 3 and 4. The webhook branch is not touched.
- [x] **T007** *(after T005, T006)* One fix commit (`fix(event-ingestion): refuse an ingest whose occurredAt is missing (#3319)`).
  Then: R1-R4 green; G1, G2 and the guard files green and unmodified; the full `tests/EventIngestion.*.Tests` and
  `tests/Architecture.Tests` suites green; `dotnet build -c Release` clean; `dotnet format --verify-no-changes` clean. Confirm the
  `src/` diff is exactly the four files (SC-005). Return the verbatim test summary.

## Phase 4: Verify (orchestrator, phase 5)

- [ ] **T008** *(after T007)* Run plan *Verification* steps 1-2 on the stack (step 3 optional) and write the verification note on the
  PR, citing leg *Event → overlay state* with "no figure moves; not re-measured".

## Dependencies

```
T001 ─┐
T002 ─┼─> T004 ─> T005 ─┬─> T007 ─> T008
T003 ─┘          T006 ─┘
```

- T002 and T003 own disjoint files and run in parallel. T005 and T006 likewise.
- T004 blocks the fix: the engineer starts from its verbatim output.
- Nothing here is foundational in the ADR-0109 sense: no `Shared.Kernel`, `Shared.Contracts` or AppHost change.

## Bisect note

The red commit (T004) leaves `MqttEnvelopeParsingTests` and `ManualIngestRequiresOccurredAtTests` failing until the fix commit (T007)
lands directly after it. Both commits build on their own. A `git bisect` that lands on the red commit gets a `bad` verdict for this
reason; re-run from one commit over (CLAUDE.md, *Stacked PRs*).
