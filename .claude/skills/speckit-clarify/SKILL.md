---
name: "speckit-clarify"
description: "Identify underspecified areas in the current feature spec by asking up to 5 highly targeted clarification questions and encoding answers back into the spec."
argument-hint: "Optional areas to clarify in the spec"
compatibility: "Requires spec-kit project structure with .specify/ directory"
metadata:
  author: "github-spec-kit"
  source: "templates/commands/clarify.md"
user-invocable: true
disable-model-invocation: false
---

## User Input

```text
$ARGUMENTS
```

The input, if any, names what to clarify first.

## Steps

1. **Find the spec.** Run `.specify/scripts/powershell/check-prerequisites.ps1 -Json -PathsOnly` and take
   `FEATURE_SPEC`. Without PowerShell, read the directory from `.specify/feature.json`. No spec → stop and name
   `/speckit-specify`.
2. **Look for what is open.** Every `[NEEDS CLARIFICATION]` first, then what the spec leaves out:
   - scope, roles and permissions, and what is out of scope;
   - states, identity and uniqueness, and two people changing the same thing;
   - failure: an outage, a retry, a late or repeated message, empty and error states;
   - security and fab boundaries, and the latency leg if the change is on the §IV path;
   - a requirement or success criterion that no test can fail, and one term used for two things.
3. **Answer what you can yourself** from the code, the ADRs and the constitution. Ask only what changes the scope, the
   security, the behaviour or the tests, and what the user alone can decide. A technical choice belongs in the plan.
4. **Ask, five questions at most**, the most consequential first and together where they do not depend on each other.
   Each stands on its own, with two to four options, what each one means, and your recommendation first. Nothing worth
   asking → say so and go to step 6.
5. **Write each answer into the spec.**
   - Replace the marker or the unclear statement where it stands. Leave nothing that contradicts the answer.
   - Record the decision under `## Clarifications`, placed before *Assumptions*:
     `- YYYY-MM-DD, owner: <decision>, because <reason>`.
   - Add a scenario if the answer adds behaviour. Change nothing else.
6. **Stop.** Report the path, what was decided, what is still open and why, and the next command (`/speckit-plan`).
   Phase 1 ends at a gate (ADR-0037).
