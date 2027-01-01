---
name: "speckit-specify"
description: "Create or update the feature specification from a natural language feature description."
argument-hint: "Describe the feature you want to specify"
compatibility: "Requires spec-kit project structure with .specify/ directory"
metadata:
  author: "github-spec-kit"
  source: "templates/commands/specify.md"
user-invocable: true
disable-model-invocation: false
---

## User Input

```text
$ARGUMENTS
```

The text after `/speckit-specify` is the feature description. If it is empty, ask for it.

## Steps

1. **Number and directory.** Run `git fetch`, then
   `.specify/scripts/powershell/create-new-feature.ps1 -Json -DryRun "<short-name>"` and take its number: it counts
   every branch. Without PowerShell, take the highest number under `specs/` across `origin/*`. The directory is
   `specs/<number>-<slug>`. This command creates no branch.
2. **Create `spec.md`** from `.specify/templates/overrides/spec-template.md`. Write the directory to
   `.specify/feature.json` (git ignores it), so that the next commands find it:
   `{ "feature_directory": "specs/<number>-<slug>" }`
3. **Read before writing**: the issue, the code it concerns, the ADRs and constitution sections it touches.
4. **Fill the template.** Keep its headings and delete a section that does not apply.
   - Say what is observed and for whom, not how it will be built.
   - Cover the failure cases in the scenarios, not only the normal one.
   - Every requirement is one statement a test can fail.
   - A success criterion names a figure or an observation.
   - Cite at least one ADR.
5. **Open points.** A guess that is safe to hold goes under *Assumptions*. What changes the scope, the security or the
   behaviour is marked `[NEEDS CLARIFICATION: question]`, three at most, and put to the user with options and a
   recommendation. Replace the marker with the answer.
6. **Check your own text**: no contradiction, no requirement without a scenario, scope bounded, no marker left that the
   user has answered. Write no checklist file.
7. **Stop.** Report the path, the open points and the next command (`/speckit-clarify` or `/speckit-plan`). Phase 1 ends
   at a gate (ADR-0037).
