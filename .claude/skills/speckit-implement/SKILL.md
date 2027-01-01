---
name: "speckit-implement"
description: "Execute the implementation plan by processing and executing all tasks defined in tasks.md"
argument-hint: "Optional implementation guidance or task filter"
compatibility: "Requires spec-kit project structure with .specify/ directory"
metadata:
  author: "github-spec-kit"
  source: "templates/commands/implement.md"
user-invocable: true
disable-model-invocation: false
---

## User Input

```text
$ARGUMENTS
```

## Steps

1. **Setup.** Run `.specify/scripts/powershell/check-prerequisites.ps1 -Json -RequireTasks -IncludeTasks` and read
   `FEATURE_DIR`. Without PowerShell, take the directory of the feature you were given. If `tasks.md` is missing, stop
   and name `/speckit-tasks`.
2. **Read** `tasks.md`, `plan.md`, `spec.md` and the code the tasks name.
3. **Work through the tasks in their order.** Only tasks marked `[P]` may run side by side.
   - **Test task**: run it and keep the output verbatim for the PR. New behaviour must fail on an assertion, for the
     right reason. A refactor must pass.
   - **Implementation task**: make those tests pass without editing them. If one would have to change, stop: the
     behaviour or the plan is wrong.
   - Before each commit, build Release and run the affected test projects. One commit per task.
   - Tick the task in `tasks.md` in the same commit.
4. **When a task cannot be done as written**, stop and say why. Do not widen the task or work around it.
5. **At the end**, compare the result with every requirement of the spec. Report what is done, what is not, and what
   was not checked. The next step is `/verify` (phase 5).
