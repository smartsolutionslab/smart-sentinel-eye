# ADR-0200: Architecture.Tests holds boundary rules and convention guards, within a stated bound

**Status:** **Accepted** by the owner on 2026-12-27, on #3649. It records the owner's decision of 2026-10-21 on issue 2057.
**Date:** 2026-12-26
**Supersedes:** ADR-0083
**Relates to:** ADR-0027, ADR-0044, ADR-0139, ADR-0144, spec 059, issues 2028, 2057 and 2058

## Context

ADR-0083 limited `SmartSentinelEye.Architecture.Tests` to NetArchTest boundary rules. Convention rules were to be
enforced by review, and its first example was "no primitives in commands". It allowed for a second look "if convention
drift becomes visible".

Drift became visible, and the project grew the other way. On 2026-12-26 it holds 233 `.cs` files, 180 of them
`*Tests.cs`. One of them, `BoundaryTests.cs`, uses NetArchTest. `PrimitiveBoundaryTests` fails the build on a rule of
the kind ADR-0083 left to review; ADR-0139 decided that and did not mention ADR-0083. No ADR ever cited it.

## Decision

**The project holds two kinds of test: boundary rules and convention guards.** The guards that are there stay there.

A new guard belongs in the project when all three hold:

1. **It checks something already written.** The constitution, an accepted ADR or a rule in `CLAUDE.md` states the rule,
   or the guard compares a record with the repository. A guard does not introduce a rule of its own.
2. **It is about the repository, not about one type.** What a single class or aggregate does is tested in that
   context's own test project.
3. **It runs without a container or a network.** What needs the running stack belongs in `Integration.Tests`.

## Consequences

- **Positive:** the record says what the project is. Nobody has to ask again whether ADR-0083 forbids a guard.
- **Positive:** rules that a reviewer would have to remember stay in the build.
- **Negative:** the guards are code to maintain, and the project is large (about 55 000 lines).
- **Negative:** nothing enforces the bound itself. It is applied in review.
- **Not decided:** the project also holds tests that are neither kind. 41 of the 180 files drive or read one context's
  endpoints in process, and another 41 sit in `Persistence/`, many of them characterisations of one context. This ADR
  neither endorses nor moves them.

## Alternatives considered

- **Keep ADR-0083 and move the guards out.** Rejected by the owner: it deletes gates the repository depends on, such as
  `PrimitiveBoundaryTests` and `HandlerDeconstructionTests`.
- **Leave the contradiction.** Rejected: the next reader of ADR-0083, person or agent, would believe it.

## Implementation notes

`CLAUDE.md` no longer lists a "narrower Architecture.Tests scope" as a difference from Yumney. The agent briefs were
checked; none states the old scope. To count again:

```sh
git ls-files 'tests/Architecture.Tests/*.cs' | wc -l
git ls-files 'tests/Architecture.Tests/*Tests.cs' | wc -l
git grep -l 'using NetArchTest' -- 'tests/Architecture.Tests/*.cs'
```
