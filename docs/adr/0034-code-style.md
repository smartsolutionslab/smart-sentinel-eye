# ADR-0034: Code Style Enforcement

**Status:** Accepted (extended by ADR-0064: line length 160, and ADR-0084: SonarAnalyzer metrics; amended 2026-12-26, issue 2924: the hook checks and does not fix)
**Date:** 2026-05-25

## Context

Consistent formatting is a precondition for productive review — every
keystroke spent on whitespace or trailing-newline arguments is a
keystroke not spent on the actual change. The codebase mixes C# and
TypeScript with smaller amounts of YAML and Markdown. Each ecosystem
has its own toolchain.

## Decision

- **`.editorconfig`** at the repository root encodes shared formatting
  rules (line endings, indent style/size, trim trailing whitespace,
  final newline) plus C#-specific style rules.
- **C#:** `dotnet format` against the analyzer rules baked into
  .NET 10 + Roslyn analyzers:
  - `EnableNETAnalyzers=true`
  - `AnalysisLevel=latest`
  - `TreatWarningsAsErrors=true` in `Release` configuration
- **TypeScript / React:** ESLint + Prettier. Each app and `apps/shared`
  has its own `eslint.config.js`; the Prettier config is at the root.
- **YAML / Markdown:** Prettier defaults.
- **Husky** installs a pre-commit hook (`scripts/pre-commit.mjs`) that
  **checks** the staged files and never changes them:
  - `dotnet format --verify-no-changes` for staged C# files, run per
    owning project, or once for the solution above three projects;
  - `prettier --check` for staged files inside the scope of
    `format:check`.

  It does not run ESLint; CI does. It fixes nothing, so that a partly
  staged file cannot take unstaged changes into the commit.
- **CI** verifies via `--verify-no-changes` and ESLint failure as
  PR-blocking checks (ADR-0033). A bypassed hook still fails the PR.

## Consequences

- **Positive:** style debates effectively over before they start.
- **Positive:** PR diffs reflect only meaningful changes.
- **Negative:** small per-commit latency from the pre-commit hook.
  Staged-files-only keeps it bounded.
- **Negative:** `TreatWarningsAsErrors=true` in Release builds forces
  warnings to be resolved or explicitly suppressed before release.
  Worthwhile; documents intent.

## Alternatives Considered

- **CSharpier + Prettier**: more opinionated, zero-config formatter
  for C#. Reasonable choice; rejected because `dotnet format` is the
  Microsoft default and integrates with the analyzer infrastructure
  we want anyway. Reconsider if `dotnet format` proves unreliable.
- **CI-only enforcement (no Husky)**: slower feedback loop;
  developers discover formatting issues only after pushing. Rejected
  in favor of staged-files-only pre-commit hooks.
- **`.editorconfig` only, no formatter**: relies entirely on developer
  hygiene. Drifts over time.

## Implementation Notes

- Repo-root `.editorconfig` is committed alongside this ADR.
- The hook was built by spec 355 (issue 2869). This ADR first promised a
  hook that fixes files; the amendment of 2026-12-26 records the one that
  exists.
