---
name: "speckit-plan"
description: "Execute the implementation planning workflow using the plan template to generate design artifacts."
argument-hint: "Optional guidance for the planning phase"
compatibility: "Requires spec-kit project structure with .specify/ directory"
metadata:
  author: "github-spec-kit"
  source: "templates/commands/plan.md"
user-invocable: true
disable-model-invocation: false
---

## User Input

```text
$ARGUMENTS
```

## Steps

1. **Setup.** Run `.specify/scripts/powershell/setup-plan.ps1 -Json`. It copies the plan template to `IMPL_PLAN`
   **and overwrites a plan that is already there**, so do not run it to revise one. Without PowerShell, copy
   `.specify/templates/overrides/plan-template.md` beside the spec.
2. **Read** the spec, `.specify/memory/constitution.md`, the ADRs the spec cites, and the code that will change. If the
   spec still holds a `[NEEDS CLARIFICATION]`, stop and say so.
3. **Fill the template.** Keep its headings and delete a section that does not apply.
   - Cut the work into slices that can each ship, and give the reason for the order.
   - Name the files that change, and every contention file (ADR-0109).
   - Say for each slice what is tested, and whether phase 4a starts red or green (ADR-0139, ADR-0144).
   - An open technical question is answered from the code or the documentation, not from memory. The answer and the
     rejected alternatives go under *Decisions*.
4. **One file is the normal case.** Write `research.md`, `data-model.md`, `contracts/` or `quickstart.md` only when the
   content is too long for the plan.
5. **Check against the constitution and the ADRs.** A conflict stops the plan: it needs an ADR or another approach.
6. **Stop.** Report the path, the decisions that need the user, and the next command (`/speckit-tasks`). Do not write
   the plan into `CLAUDE.md`. Phase 2 ends at a gate (ADR-0037).
