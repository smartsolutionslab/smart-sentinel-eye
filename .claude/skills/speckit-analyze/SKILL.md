---
name: "speckit-analyze"
description: "Perform a non-destructive cross-artifact consistency and quality analysis across spec.md, plan.md, and tasks.md after task generation."
argument-hint: "Optional focus areas for analysis"
compatibility: "Requires spec-kit project structure with .specify/ directory"
metadata:
  author: "github-spec-kit"
  source: "templates/commands/analyze.md"
user-invocable: true
disable-model-invocation: false
---

## User Input

```text
$ARGUMENTS
```

The input, if any, names what to look at first.

**Read only.** Change no file. Run this after `/speckit-tasks` and before `/speckit-implement`.

## Steps

1. **Load.** Run `.specify/scripts/powershell/check-prerequisites.ps1 -Json -RequireTasks -IncludeTasks` and take
   `FEATURE_DIR`. Without PowerShell, read the directory from `.specify/feature.json`. Read `spec.md`, `plan.md` and
   `tasks.md` there, `.specify/memory/constitution.md`, and the ADRs they cite. A missing file → stop and name the
   command that writes it.
2. **Compare.**
   - **Coverage:** every requirement, scenario and success criterion has a task, and every task serves one of them.
   - **Contradiction:** between the three files, between requirements, or in the order of the tasks.
   - **Constitution and ADRs:** a conflict, a missing gate, or an ADR cited for something it does not say.
   - **Testability:** a requirement no test can fail, or an adjective without a figure.
   - **Phase 4a:** every slice says red or green, and its test task comes before its code (ADR-0139, ADR-0144).
   - **Loose ends:** a marker left open, a file or term that only one of the three knows, the same thing stated twice.
3. **Check each finding against the text** before you report it. Quote the place; do not infer what is not there.
4. **Report** one table, most severe first, and below it the requirements without a task and the tasks without a
   requirement. Nothing found → say so in one line.

   | Severity | Where | Finding | Proposed fix |
   |---|---|---|---|

   - **Critical:** breaks the constitution or an ADR, or a requirement has no task.
   - **High:** a contradiction, or a requirement that cannot be tested.
   - **Low:** everything else worth a change. Leave out matters of taste.
5. **Stop.** Name what must be fixed before `/speckit-implement`, and ask whether to make those edits.
