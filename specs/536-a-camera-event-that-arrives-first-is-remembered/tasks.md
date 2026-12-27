# Tasks 536: A camera event that arrives before its stream is remembered

**Spec**: [spec.md](spec.md) · **Plan**: [plan.md](plan.md) · **Issue**: #3434 (feature-level, no per-task issues) ·
**Status**: approved by the owner on 2026-12-27

**Lane**: supervised. **Colour**: red. **Security review**: yes, because one more message carries a camera address.

**Board gate**: whether #3434 is on Project #13 was not checked; this session cannot reach GitHub's project API.

**Rules for every task**
- The test task runs first and records its failure verbatim. The fix task may not edit those tests.
- A test task adds the fields and parameters it needs, unused, so that its commit compiles. Red means a failed
  assertion.
- One commit per task from T001 to T006, and each must build on its own.
- Not touched: the `Stream` aggregate, the registration handler and its chain, migrations, CI shard files.

## Slice 1: the retirement says where the camera was

- [ ] **T001 (tests, red)** FR-003, FR-004
  - Add the optional `Url` to `CameraRetiredV1` and the address to `CameraRetiredDomainEvent`, neither passed on yet.
  - `CameraRetirementTests`: retiring raises the event with the camera's address.
  - New `CameraRetiredDomainEventHandlerTests`: the published message carries that address.
  - `AuditPayloadRedactionTests`: the stored `Url` is an origin; a message without one stores null.
  - `AuditPayloadRedactionCoverageTests` is expected to fail too, because the new field is unclassified.
- [ ] **T002 (fix)** `Camera.cs`, the CameraCatalog event handler, the audit register, the dry-run count and its log
  line, `docs/runbooks/audit-observability.md`.

## Slice 2: an early event creates the row (needs slice 1)

- [ ] **T003 (tests, red)** FR-001, FR-002, FR-006, FR-007
  - Extend `RetireStreamCommand` and `RepointStreamCommand`; the handlers ignore the new fields for now.
  - New `CameraEventBeforeRegistrationTests`: the five orders of plan §3, through the real event handlers.
  - A retirement without an address, or with a refused one, creates no row and logs one line.
  - Edit the three tests the spec names that pin "no row, nothing saved" for an address change.
- [ ] **T004 (fix)** Both command handlers, both integration-event handlers, `Log.cs`, and the consumed-events part of
  `docs/domain/stream-distribution.md`.

## Slice 3: a lost insert is retried (needs slice 2)

- [ ] **T005 (tests, red)** FR-005
  - Both failure-policy test classes: a unique violation on `streams` is retried after 100 ms, 500 ms and 2 s, then
    dead-lettered; one on another table is dead-lettered at once.
  - The registration chain still has no rule; its existing test stays unmodified.
  - Edit `A_policy_file_holds_its_own_rule_and_no_other` to expect exactly the two rules.
- [ ] **T006 (fix)** The shared predicate and one rule in each of the two policies.
- [ ] **T007 (integration tests, real Postgres)** Two tests in `ProvisionRetireRaceIntegrationTests`: a registration
  commits between the load and the insert, once against a retirement and once against an address change. The first
  attempt fails with 23505 on `streams`; the second reaches the right state. These pin the database's part and are
  expected green. Own commit.

## Checks before a PR

- [ ] **T008** Release build, format, and the affected test projects: CameraCatalog, StreamDistribution,
  AuditObservability, Architecture. Then the three mutations of plan §5, each turning a named test red, then reverted.
- [ ] **T009 (phase 5)** The two wrong orders on a booted stack, including a MediaMTX restart (plan §6). Write
  `verification.md`. If the stack does not run here, say so there.
- [ ] **T010 (phase 6)** Code review and security review of the whole diff. Fix or record every finding.
- [ ] **T011 (phase 7)** Ask the owner before opening the PR against `develop`. The PR quotes the red output of T001,
  T003 and T005 and names the four edited tests.

## Coverage

| Requirement | Tasks |
|---|---|
| FR-001, FR-002, FR-006, FR-007 | T003, T004 |
| FR-003, FR-004 | T001, T002 |
| FR-005 | T005, T006, T007 |
