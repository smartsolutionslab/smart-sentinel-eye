---
name: "speckit-tasks"
description: "Generate an actionable, dependency-ordered tasks.md for the feature based on available design artifacts."
argument-hint: "Optional task generation constraints"
compatibility: "Requires spec-kit project structure with .specify/ directory"
metadata:
  author: "github-spec-kit"
  source: "templates/commands/tasks.md"
user-invocable: true
disable-model-invocation: false
---

## User Input

```text
$ARGUMENTS
```

## Steps

1. **Setup.** Run `.specify/scripts/powershell/setup-tasks.ps1 -Json` and read `FEATURE_DIR`, `TASKS_TEMPLATE` and
   `AVAILABLE_DOCS`. Without PowerShell, use `.specify/templates/overrides/tasks-template.md` beside the plan.
2. **Read** `spec.md`, `plan.md` and whatever else `AVAILABLE_DOCS` lists.
3. **Write `tasks.md`** from the template, one section per slice of the plan, in its order.
   - **Tests come first, always** (ADR-0139, ADR-0144). New behaviour: a task whose tests are seen failing, then the
     task that makes them pass. Refactor: a task that shows the covering tests green, then the change.
   - A task is one commit that builds on its own. It names its files and the requirement it serves, so that someone who
     has read only the spec and the plan can do it.
   - Format: `- [ ] **T001 (tests, red)** FR-001: …`, numbered in the order of execution. Add `[P]` only when a task
     shares no file with the ones beside it.
   - The last tasks are the build and the affected test projects, then phases 5, 6 and 7.
4. **Check**: every requirement and every scenario of the spec has a task, and no task lacks a requirement.
5. **Stop.** Report the path, the number of tasks and what can run in parallel. Create no issue per task; only the
   feature's issue belongs on the board. Phase 3 ends at a gate (ADR-0037).
