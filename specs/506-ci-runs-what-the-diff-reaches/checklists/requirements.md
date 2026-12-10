# Specification Quality Checklist: A pull request runs what its diff reaches; develop runs everything

**Purpose**: Check that the specification is complete and of good quality before planning starts
**Created**: 2026-12-10
**Feature**: [spec.md](../spec.md)

## Content Quality

- [x] No implementation details (languages, frameworks, APIs). The spec states what must be selected and why. Job topology, script names
      and filter syntax are left to plan.md. The named guards and files are existing constraints, not design.
- [x] Focused on user value and business needs: queue time and job count under a 20-slot shared plan.
- [x] Written for its stakeholders, who here are the owner and the autonomous lane.
- [x] All mandatory sections completed.

## Requirement Completeness

- [x] No [NEEDS CLARIFICATION] markers remain. Q1 (FR-037, Scenarios 4.3 and 4.4) and Q2 (FR-031, Scenario 1.8) were answered by the
      owner at the Specify gate on 2026-12-10.
- [x] Requirements are testable and unambiguous.
- [x] Success criteria are measurable, with the command, the metric definitions and the baseline run named.
- [x] Success criteria are free of implementation detail, expressed as minutes, job counts and verdict outcomes.
- [x] All acceptance scenarios are defined: happy path, conflict, bad input and auth for each story.
- [x] Edge cases are identified.
- [x] Scope is clearly bounded (Out of scope).
- [x] Dependencies and assumptions are identified (A1–A4, F1–F11).

## Feature Readiness

- [x] All functional requirements have clear acceptance criteria.
- [x] User scenarios cover the primary flows: full runs, selective .NET and integration, frontend and e2e, and a red develop.
- [x] The feature meets the measurable outcomes defined in Success Criteria.
- [x] No implementation details leak into the specification.

## Notes

- The `before_specify` git hook (create a feature branch) was **not** run. The brief fixes the worktree branch as `ci/selective-pipeline`.
- Estimates come from the baseline run and from replaying 200 merged PRs against the rules. They are labelled *estimate* in the spec and
  are not gate thresholds.
