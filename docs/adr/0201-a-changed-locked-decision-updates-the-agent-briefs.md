# ADR-0201: An ADR that changes a locked decision updates the agent briefs in the same change

**Status:** **Accepted** by the owner on 2026-12-27, on #3649. It records the owner's decision of 2026-10-21 on issue 2081.
**Date:** 2026-12-26
**Relates to:** ADR-0139, ADR-0141, ADR-0144, ADR-0200, spec 068, issues 2058 and 2081

## Context

A subagent works from its brief in `.claude/agents/` and its task. In the autonomous lane (ADR-0144) no person reads
over its shoulder, so a wrong brief produces wrong work, reviewed by an agent whose brief may be wrong the same way.

ADR-0141 enabled nullable reference types and did not check the briefs. Two of them said "NRT disabled" for eleven more
days. `AgentBriefClaimTests` now catches claims a machine can check: an ADR number, a path, a CI job. It cannot catch
that one, because it is about meaning. Only the author of the change knows which claims it makes false.

## Decision

**An ADR that changes a locked decision checks `.claude/agents/*.md` for claims it makes false, and corrects them in
the same change.** `docs/adr/_template.md` asks the question as a checklist line, and `CLAUDE.md` states the rule in
one sentence.

## Consequences

- **Positive:** the check happens where the knowledge is, at the moment of the change.
- **Negative:** this is a rule by review. ADR-0139 and ADR-0200 move rules into the build because a rule someone has to
  remember drifts, and this one can drift too. It is accepted because no test can judge whether a sentence is still true.
- **Negative:** a change that invalidates a brief without an ADR is not covered.
- **Not decided:** whether `.claude/commands/*.md` carry the same obligation. `AgentBriefClaimTests` already covers their
  machine-checkable claims.

## Alternatives considered

- **Rely on the guard alone.** Rejected: of the four wrong claims found on 2026-09-03 it catches two, and the two it
  misses are the ones that lived eleven days.
