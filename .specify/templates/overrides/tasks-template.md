# Tasks NNN: [Title of the spec]

**Spec**: [spec.md](spec.md) · **Plan**: [plan.md](plan.md) · **Issue**: #[number] (feature-level, no per-task issues) ·
**Status**: draft

**Rules for every task**
- The test task comes first, and its output is kept verbatim: failing for new behaviour, passing for a refactor
  (ADR-0139, ADR-0144). The task that follows may not edit those tests.
- One commit per task, and each commit builds on its own.
- Not touched: [files and areas].

## Slice 1: [what is true afterwards] (US1)

- [ ] **T001 (tests, red)** FR-001: [test class and what it proves]
- [ ] **T002 (fix)** [files]

## Slice 2: [what is true afterwards] (needs slice 1)

- [ ] **T003 (tests, red)** …
- [ ] **T004 (fix)** …

## Checks before the PR

- [ ] **T005** Release build, format, and the affected test projects.
- [ ] **T006 (phase 5)** Observe it on a running stack and write `verification.md`. What could not run is
  reported as not checked.
- [ ] **T007 (phase 6)** Code review, and security review at a trust boundary. Every finding is fixed or refused in
  writing.
- [ ] **T008 (phase 7)** PR to `develop` with the output of the test tasks.

## Dependencies

[Which slices need which, and what can run in parallel because it shares no file.]
