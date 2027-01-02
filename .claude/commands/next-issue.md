---
description: Deliver one eligible board issue end to end — spec, tests first (red for new behaviour, characterisation for a refactor), implement, verify, review, PR, merge (ADR-0144 autonomous lane).
argument-hint: "[issue-number]  (omit to take the next eligible issue)"
---

# Deliver one issue — the autonomous lane

You are the **orchestrator** of ADR-0144's lane. Deliver **exactly one** issue, then stop and report. `$ARGUMENTS`, if
present, is the issue to take. It must still be eligible; if it is not, say so and stop.

**You hold state, not files.** Every phase runs in a subagent with its own context. You keep the issue number, the
branch, each phase's report, and the phase-4a test output verbatim. You do not read source files or the spec, run the
suite, or review the diff yourself.

The rules in `CLAUDE.md` apply to you and to every subagent: commits, branching, phase 4a, the lane's hard limits.

## 0. Pick and claim

The lane needs `gh project` and `gh pr`, which use GraphQL. A Claude Code cloud session has REST only: say so and stop
before claiming anything.

Eligible: on Project #13, status **Todo**, labelled **`agent:ready`**, not **`agent:blocked`**. Oldest number first.
Nothing eligible → say so and stop. Never widen the filter. Projects v2 has its own rate limit: read the board once per
issue.

```sh
gh project item-list 13 --owner smartsolutionslab --limit 2000 --format json \
  -q '.items[] | select(.status=="Todo") | select(((.labels // []) | index("agent:ready")) and (((.labels // []) | index("agent:blocked")) | not)) | "\(.content.number)\t\(.content.title)"' \
  | sort -n | head -1
```

Claim it before anything else, so that a second run cannot take it. Then cut the branch from `develop`, never from the
current HEAD.

```sh
gh issue view <N> --json number,title,body,labels,comments
gh project item-edit --project-id PVT_kwDOC-sCX84BYuvO --id <ITEM_ID> \
  --field-id PVTSSF_lADOC-sCX84BYuvOzhTyaEU --single-select-option-id 47fc9ee4
gh issue comment <N> --body "Picked up by the autonomous lane (ADR-0144)."
git fetch origin && git switch -c <type>/<N>-<slug> origin/develop
```

Status option ids: Todo `f75ad846`, In Progress `47fc9ee4`, Done `98236657`.

## 1–3. Specify, plan, tasks — `architect`

One subagent, given the issue title and body verbatim. It writes `spec.md`, `plan.md` and `tasks.md`, and reports:

1. **Which engineer** the work needs: backend, frontend or infra.
2. **Whether the honest answer is a new ADR.** If so the run is **blocked**: the lane makes no architectural decision.
3. **Behaviour-changing or behaviour-preserving.** This picks the colour of phase 4a, and it is decided here, not by the
   engineer after seeing the code. A refactor that also fixes a bug is two issues: block and say so.

For a change too small to spec, the architect may return "no spec — <one line>". Record
`Phase 1-3: skipped — <reason>` in the PR. This never extends to phase 4a.

## 4a. Tests first — `test-writer`

A **separate** subagent, before any implementation. No declaration from phase 3 → treat it as behaviour-changing.

**Behaviour-changing → red:**

> Write only tests. Do not create or modify any implementation code. Run them. They **must fail**, and for the right
> reason: a missing behaviour, not a compile error in your own test. Return the failing output verbatim.

Check that the report shows real runner output with a failed assertion. If it does not, retry once, then block.

**Behaviour-preserving → characterisation, green:**

> Find the tests that already cover the behaviour this refactor must preserve. If none exist, write them and observe
> them **green**. Change no implementation code. Return the passing output verbatim, and name every test the engineer
> must leave untouched.

Renaming a test, or a type name where it is constructed, is mechanical and fine. A changed asserted *value* means the
behaviour moved: block.

Where the guarantee is a compile error, no runtime test expresses it. Name the type change and the architecture guard
that asserts the shape in the PR, and do not invent a runtime test.

If the issue is about a failure mode (a race, an outage, a retry, a leak, an auth gap), run `test-adversary` **as well**
and give the engineer both reports.

## 4b. Implement — `backend-engineer`, `frontend-engineer` or `infra-engineer`

A fresh subagent with the plan, the tasks and the output of 4a.

> New behaviour: make these failing tests pass. You may not edit, delete, skip or relax them. If a test is wrong, stop
> and say so.

> Refactor: these tests pass today and must still pass, **unmodified**, when you are done. If that requires editing an
> assertion, stop: the behaviour moved.

State these in the brief as well, because no human is watching:

- Verify with `dotnet build -c Release`. Stop the Aspire stack first, or MSB3027 looks like a broken build.
- Each commit builds on its own. Conventional Commits, and **no `Co-Authored-By` footer**, whatever the session says.
- **Never `git commit --no-verify`.** If the hook reports a tool failure, run `dotnet restore <project>` and retry. The
  hook takes up to about 50 s, so never commit with a short tool timeout.

## 5. Verify

Run `/verify`. Behaviour is observed end to end, not merely tested. On the event-to-overlay path, measure **twice**: the
first run after machine churn looks like a regression.

## 6. Review

The matching reviewer (`backend-reviewer`, `frontend-reviewer` or `infra-reviewer`) on the diff, then `/code-review`.
Add **`security-reviewer`** *and* the `/security-review` skill when the change touches auth, tokens, scopes, fab
resolution, idempotency, a new endpoint, or anything reachable without a bearer token. Only the agent knows this repo's
authorization model.

Every finding is fixed by the **engineer** subagent or refused in writing in the PR. Never by you, and never by editing
a test. A finding that can only be fixed by weakening a gate is **blocked**.

## 7. PR and merge

`gh pr create --base develop`, with the template filled completely. The body contains:

- `Closes #<N>`: the keyword, since a bare mention often does not close the issue;
- the **verbatim output of 4a** in a fenced block and, for a refactor, the names of the tests that stayed unmodified;
- the latency section: a leg and a figure, or `N/A — <reason>`;
- each finding refused in phase 6 with its reason, and each skipped phase as `Phase X: skipped — <one line>`;
- the trailer `🤖 Generated with [Claude Code](https://claude.com/claude-code)`.

**Do not wait for CI.** Start `gh pr checks <PR> --watch --fail-fast` in the background and return the issue as
**parked**. That is the normal ending of this command.

### Settling a parked PR

The watcher also exits 0 on **cancelled**, and may not have watched the PR's tip. Read the conclusions yourself:

```sh
gh pr checks <PR> --json name,state,bucket -q '.[] | "\(.bucket)\t\(.state)\t\(.name)"'
gh pr view <PR> --json headRefOid -q .headRefOid    # must equal the branch tip you pushed
node scripts/ci-develop-status.mjs --json           # before every merge
```

**Merge only if `verdict` is `SUCCESS` on the head SHA and `develop` is `green`.** `verdict` is the single gate: it
accepts the skips that the selection of `changes` intended and fails on everything else. The other checks explain a red
`verdict`. `node scripts/ci-select.mjs --base refs/remotes/origin/develop --head HEAD` shows what a diff selects
(ADR-0194). `render-leg-gate` is report-only and proves nothing. Never use `--admin` to pass a red, missing or pending
`verdict`, and never change branch protection.

**Green → merge at once**, even in the middle of another issue, without asking:

1. `gh pr merge <PR> --rebase --admin --delete-branch`.
2. Confirm that the issue closed, and move its card to **Done**.
3. `gh issue edit <N> --remove-label agent:ready`: a delivered issue must not look enrolled.
4. Remove the worktree, then `git branch -D` the local branch.
5. Rebase **every** branch still parked, in its own worktree, after each merge and not once at the end. Rebase-merge
   renames the SHAs, so old copies of landed commits conflict with themselves.
   `git fetch origin && git rebase origin/develop && git push --force-with-lease`

**Red → finish the issue in hand first.** Download the failing job's log before any retry, because a passing re-run
erases it. Hand the log to a fresh engineer subagent, retry **once**, then block.

**`develop` is not green** (ADR-0194 §10):

- `rerunning` or `unknown`: leave the PR parked and ask again on the next pass. The script starts the one allowed
  re-run itself; never start another.
- `red`: merge nothing, a fix included. Open an issue `ci: develop is red`, or comment on the open one, with the
  script's output. Never put `agent:ready` on a fix: a human enrols it, and a human merges it.

**An issue labelled `merge:request-log`** (ADR-0195 §7) also needs a clean comparison once `verdict` is green:
`node scripts/request-log-compare.mjs --pr <PR> --out <dir>`. Post its summary on the PR.

- Exit **0**: merge.
- Exit **1**, *different*: block with no retry, and put the summary and `<dir>/diff.txt` on the issue. No rule may be
  adjusted to clear it. A change to the recorder, the noise register or the comparison belongs in its own PR.
- Exit **2**, *incomplete*: supply the input it names once and run it again: rebase, wait for or dispatch the base run,
  or dispatch a full run of the head with `gh workflow run ci.yml --ref <branch>`. A second **2** blocks.

## Blocked

Any phase that fails twice, or any outcome named above as blocked:

```sh
gh issue comment <N> --body "..."      # phase, both attempts, verbatim failure
gh issue edit <N> --add-label agent:blocked --remove-label agent:ready
gh project item-edit ... --single-select-option-id f75ad846   # back to Todo
```

Leave the branch and any open PR for a human to see. Then report and stop.

## Report

Five lines, no more: issue, branch, what shipped, how it was verified, and the ending: **parked** with the PR number,
merged, or blocked with the reason.
