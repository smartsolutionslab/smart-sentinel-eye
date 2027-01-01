---
name: "speckit-constitution"
description: "Create or update the project constitution from interactive or provided principle inputs, ensuring all dependent templates stay in sync."
argument-hint: "Principles or values for the project constitution"
compatibility: "Requires spec-kit project structure with .specify/ directory"
metadata:
  author: "github-spec-kit"
  source: "templates/commands/constitution.md"
user-invocable: true
disable-model-invocation: false
---

## User Input

```text
$ARGUMENTS
```

## Steps

An amendment follows §Governance of `.specify/memory/constitution.md`. **Without an ADR there is no amendment**, and the
autonomous lane makes none (ADR-0144).

1. **Read** the constitution, the ADRs on the section concerned, and the tests that read the document:
   `grep -rl "constitution.md" tests scripts`.
2. **Write the ADR** from `docs/adr/_template.md`, status *Proposed*: what changes, why, what it supersedes. Take the
   next free number across `origin/*`.
3. **Change only what the ADR decides.** Keep section numbers and headings, because code, tests and ADRs cite them. Bump
   the version and the amendment date, and record the amendment where the document lists them.
4. **Carry it through**: `CLAUDE.md`, `.claude/rules/`, `.claude/agents/` (ADR-0201), `CONTRIBUTING.md`, and the
   templates in `.specify/templates/overrides/`.
5. **Run** `tests/Architecture.Tests` and `pnpm test:guards`. A test that pins the old text shows a claim somebody
   relied on: settle it in the ADR instead of editing the test quietly.
6. **Stop.** The architecture lead approves the ADR and the amendment.
