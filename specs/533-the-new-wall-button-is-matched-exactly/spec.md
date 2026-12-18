# Spec 533: The New wall button is matched exactly

**Feature Branch**: `fix/3482-new-wall-locator` (cut from `origin/develop` at `afc5707e`, nothing stacked)

**Created**: 2026-12-18

**Status**: Ready for plan. No `[NEEDS CLARIFICATION]` markers remain. Judgement calls are marked **[J1]**-**[J2]** and
assumptions **[ASSUMPTION]**.

**Issue**: [#3482](https://github.com/smartsolutionslab/smart-sentinel-eye/issues/3482), *e2e: /new wall/i also matches a wall named
'E2E Focus New Wall', so wall-creating specs fail in strict mode depending on test order*. **Lane**: autonomous (ADR-0144),
`agent:ready`.

**Phase 4a colour**: **red** (behaviour-changing: the five sites stop depending on which walls earlier specs left on the stack).
Everything else in the four files is characterisation: no assertion, name or helper moves (FR-002).

**Governing decisions**:
- ADR-0108: browser e2e runs against a live Aspire stack, and every test signs in through the real Keycloak form.
- ADR-0162: e2e helpers are plain functions per surface. §3 decides where a duplicated helper lives, which this slice
  deliberately does not act on (§6, *Out of scope*).
- ADR-0139 and ADR-0144: red first, and the failure is quoted in the PR. ADR-0036: the smallest change. ADR-0109: the files this
  slice owns.

**New ADR needed**: **no.** This is a locator in five test lines. No architecture, contract or composition changes.

**Latency budget (constitution §IV): N/A for all six legs.** Only Playwright specs change. No app, service or AppHost code does.

---

## 1. The issue's claims, checked (`develop` at `afc5707e`, by reading)

| # | Claim in #3482 | Verdict | Evidence |
|---|---|---|---|
| 1 | Five sites open the dialog with `getByRole('button', { name: /new wall/i })` | **True** | `e2e/in-flight-focus.spec.ts:872` and `:929`, `e2e/console-live-scene-switch.spec.ts:30`, `e2e/rule-switches-a-wall.spec.ts:39`, `e2e/wall-changes-its-scene.spec.ts:50`. No other e2e line uses it. |
| 2 | `in-flight-focus.spec.ts:921` creates a wall named `E2E Focus New Wall ${stamp}` | **True** | US7 (`:909-964`) submits it at `:946`, releases the held POST at `:958`, and sees the wall's heading at `:961`. |
| 3 | Each listed wall is a `<button>` whose accessible name contains the wall's name | **True** | `apps/management-web/src/features/walls/WallsPage.tsx:52-59`: a native `<button>` containing the name (`<h2>`) and `Showing: <layout>`. Its accessible name is `<wall name> Showing: <layout>`. |
| 4 | The header button's accessible name is exactly `New wall` | **True** | `WallsPage.tsx:35`: `<Button …>New wall</Button>`. `Button` renders a native `<button>` with no `aria-label` (`apps/shared/src/ui/primitives/Button.tsx:134-149`), so the name is its text. |
| 5 | A list entry can never be named exactly `New wall` | **True** | Every entry's name ends in `Showing: …` (claim 3). That holds even for a wall literally named `New wall`. |
| 6 | Whether it fails depends on test order | **True** | Walls cannot be deleted or archived: `src/LayoutComposition/Api/WallEndpoints.cs:34-86` maps only create, read, list, edit scenes and switch. No teardown sweeps walls (the three `e2e/support/*.teardown.ts` cover cameras, layouts and overlays). So a `… New Wall …` wall stays for the stack's lifetime. With `workers: 1` and `fullyParallel: false` (`playwright.config.ts:16-18`), the shard plan decides whether US7 runs first. |
| 7 | Seen on #3279 (run 50289202985) and #3486 (run 50324394055) | **Reported, not re-observed here** | The issue body and its comment quote `strict mode violation: getByRole('button', { name: /new wall/i }) resolved to 2 elements` on every recorded attempt. |

**Two consequences that the issue does not state, both found by reading:**
- **A developer's stack is persistent by default.** `PersistentStack` is absent or unparseable there, so it means true
  (`src/AppHost/StackLanes.cs:22-28`). Once US7 has passed there, every later local run of the five sites can collide, and nothing
  can remove the wall.
- **The collision races the list.** `openSection` waits for the `Walls` heading only (`e2e/support/management-navigation.ts:43-46`).
  The page renders that heading before the walls list loads (`WallsPage.tsx:32-47`). So the old locator fails only if the list has
  rendered by the time the click resolves. CI hit this on every recorded attempt. The exact locator removes the timing dependence:
  it resolves to one element whether or not the list has rendered.

## 2. The decision

At all five sites, `getByRole('button', { name: /new wall/i })` becomes `getByRole('button', { name: 'New wall', exact: true })`.
Nothing else in `e2e/` changes. The suite's wall names are legitimate data and stay as they are, including `:921`.

**[J1] `exact: true`, not the anchored regex `/^new wall$/i`.** Both match the whole name, so either one fixes the defect. The
anchored regex is the more common idiom in these files (`/^save$/i` is the next locator at every site). `exact: true` is chosen for
three reasons:
- the issue's acceptance asks for "an exact locator";
- `e2e/` already uses it for buttons (`overlay-shapes.spec.ts:43`, `{ name: 'Add', exact: true }`) and `openSection` uses it for
  headings;
- it also pins the copy's case, so if the copy changes, these sites fail loudly at the click.

## 3. User stories

### US1 (P1): A wall-creating spec opens the New wall dialog whatever walls earlier specs left behind

As **the CI e2e job**, or **a developer re-running e2e against a persistent stack**: a spec that creates a wall clicks the Walls
page's `New wall` button and nothing else. A wall listed with `New Wall` in its name, left by an earlier spec, a retry or a
developer, cannot turn that click into a strict-mode violation.

**Why P1:** it is the whole defect, and it reddens unrelated PRs (#3279 was a `golang` digest bump, #3486 a focus fix).

**Independent test (plan §5):** on a fresh `PersistentStack=false` stack, seed a wall named `Decoy New Wall <stamp>` through the
console. Then run the six tests behind the five sites:
- on develop's locator, each fails with the strict-mode violation;
- with the fix, on a fresh stack seeded the same way, all six pass.

```gherkin
Feature: The wall-creating specs open the New wall dialog by its exact name

  Scenario: Happy path. No colliding wall is listed
    Given a fresh stack, signed in as the operator, on the Walls page
    When a spec clicks the button named exactly "New wall"
    Then the "New wall" dialog opens
    And the spec goes on to pass, its assertions unchanged

  Scenario: Conflict. A wall named "Decoy New Wall <stamp>" is listed
    Given that wall's list entry is rendered on the Walls page
    When a spec clicks the button named exactly "New wall"
    Then the locator resolves to one element, the header button
    And the "New wall" dialog opens

  Scenario: Conflict. US7's own wall is still listed on its retry
    Given an attempt of in-flight-focus US7 saved "E2E Focus New Wall <stamp>" and then failed
    When Playwright retries US7
    Then the retry opens the dialog at the second in-flight-focus site, and does not fail on its own earlier wall

  Scenario: Bad-request analogue. A wall literally named "New wall"
    Given a wall named "New wall" is listed
    When a spec clicks the button named exactly "New wall"
    Then the locator still resolves to one element, because the entry's name is "New wall Showing: …"

  Scenario: Bad-request analogue. The button's copy changes
    Given the header button no longer reads exactly "New wall"
    When a spec clicks the button named exactly "New wall"
    Then the click times out at that site, rather than landing on another button
```

The copy-change and `New wall`-named scenarios are established by reading (claims 4 and 5). They are not run.

**Auth: N/A.** The locator runs after `signInAsOperator`. No scope, client, realm or sign-in path changes.

### Edge cases

- **The race in §1 also affects the red evidence.** On develop, a spec whose click resolves before the list renders passes even
  with the decoy listed. Plan §5 handles this with a deterministic probe (R0), **[J2]**.
- **The other `/new …/i` locators were checked and are safe** (plan §3): no suite-created name contains their phrase.

## 4. Functional requirements

- **FR-001** The five sites in §1, claim 1, MUST use `getByRole('button', { name: 'New wall', exact: true })`.
- **FR-002** No other line in `e2e/` changes. In particular, no assertion, no entity name (`in-flight-focus.spec.ts:921` stays), no
  `e2e/support/**` file, and no extraction of the two `createWall` helpers.
- **FR-003** Only four files change: `e2e/in-flight-focus.spec.ts`, `e2e/console-live-scene-switch.spec.ts`,
  `e2e/rule-switches-a-wall.spec.ts` and `e2e/wall-changes-its-scene.spec.ts`. Nothing changes in `apps/**`, `src/**`, `.github/**`
  or `playwright.config.ts`.
- **FR-004** The red MUST be observed on develop's locators, with a decoy wall listed, and quoted verbatim in the PR (ADR-0139):
  R0, plus each of the six tests (plan §5.3).
- **FR-005** The discovered test list (`pnpm exec playwright test --list`) MUST be identical before and after the fix.

## 5. Success criteria

- **SC-001** On develop's locators, with `Decoy New Wall <stamp>` listed:
  - R0 shows `/new wall/i` resolving to 2 buttons and its click throwing `strict mode violation`;
  - R0 shows the exact locator resolving to 1 button;
  - R1-R6 fail with `strict mode violation: getByRole('button', { name: /new wall/i }) resolved to 2 elements`, subject to [J2].
- **SC-002** With the fix, on a fresh stack seeded the same way, G1-G6 pass. US7 runs first, so the later files also face its
  `E2E Focus New Wall <stamp>`, which is CI's failing order.
- **SC-003** The B0 baseline (plan §5.3) passes on develop before the decoy is seeded. The `--list` output is identical before and
  after. `pnpm lint:e2e`, `pnpm typecheck:e2e` and `pnpm format:check` are clean.

## 6. Out of scope

- **Extracting `createWall` into `e2e/support/management-walls.ts`.** ADR-0162 §3's threshold is met: the helper is in
  `rule-switches-a-wall.spec.ts:37` and `wall-changes-its-scene.spec.ts:48`. But the move is a behaviour-preserving refactor, with
  its own characterisation (ADR-0162 §6), and a fix must not carry one (ADR-0036).
- Renaming the in-flight-focus wall (the issue's optional second step). The locator is the defect.
- A way to delete or archive a wall, which is a product decision.
- Making `openSection` wait for the list. Once the locator is exact, the race no longer matters at these sites.

## 7. Locked choices

Playwright 1.64.1, as pinned, with TypeScript under `e2e/tsconfig.json`. `exact: true` is matched case-sensitively against the
whole name, with whitespace trimmed. Runs follow specs 523 and 531:
- a throwaway worktree;
- a fresh `PersistentStack=false ScenarioSimulator=false` stack, under the lane's stack lock;
- throwaway scripts copied into that worktree's `e2e/` and never committed;
- `--project=… --no-deps --workers=1`.

## 8. Assumptions

- **[ASSUMPTION]** #3482 is on Project #13, because the lane took it from there. This session's `gh` token lacks `read:project`
  (`gh project item-list 13` refuses), so the phase-3 board gate was **not re-verified** here. The orchestrator holds it.
- **[ASSUMPTION]** The `Decoy New Wall <stamp>` wall lists for the operator in the same fab as the specs' walls, because the same
  `signInAsOperator` user creates it. R0 checks this: it waits for the decoy's entry on the Walls page.
