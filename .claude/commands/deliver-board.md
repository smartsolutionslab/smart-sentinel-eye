---
description: Run the autonomous lane over the board — deliver every agent:ready issue, one at a time, until none remain (ADR-0144).
argument-hint: "[max-issues]  (default: until the board is empty)"
---

# Deliver the board

Repeat `/next-issue` until no eligible issue remains. `$ARGUMENTS`, if given, caps the number of issues.

```
while an eligible issue exists (and the cap is not reached):
    if 3 PRs are already parked:
        wait for one to conclude, and settle it
    run /next-issue                      # ends by parking a PR, not by waiting for CI
    record one line: issue, outcome, PR or block reason
    forget everything else about that issue
```

Eligibility, the phases, settling a parked PR (§7 there) and the blocked exit live in `/next-issue`. Do not restate or
reinterpret them.

## Parked PRs

- **You hold the parked list**: PR, issue, branch, worktree. With the tally it is all you carry between issues. No spec
  text, diffs, test output or file contents.
- **At most three parked at once.** At three, take no new issue and settle one first, so that a conflicting branch is
  found within hours.
- **When a watcher reports**, settle a green PR at once, even in the middle of an issue. For a red one, finish the issue
  in hand first. An issue labelled `merge:request-log` also needs a clean request-log comparison (§7 there, ADR-0195).
- **After every merge, rebase every branch still parked.** One that conflicts irreconcilably is a blocked issue, not a
  reason to stop the run.
- **While `develop` is red, merge nothing.** If it is still red when nothing else is left to do, stop and report that.

The board does not show whether a card in In Progress is unopened, parked or merged. After an interruption, recover the
list from GitHub and settle those PRs, by the rules of §7, before taking a new issue:

```sh
gh pr list --state open --json number,headRefName,statusCheckRollup
```

## Stopping

Stop, and say which of these happened:

- **No eligible issue.** The expected ending. Settle the parked PRs that have concluded. Do not hold the loop open for
  the others.
- **The cap was reached.**
- **Three consecutive issues blocked.** Something is wrong with the environment, not with three unrelated issues. Say
  what the failures had in common.
- **The Projects v2 rate limit is exhausted.** Report where the loop got to; do not poll it.

Never widen eligibility to keep going.

## Report

A table (issue, title, outcome, PR), then the tally: delivered, blocked, skipped, **still parked**. A parked row names
its PR and says its checks were still running; never report it as delivered. End with one line naming what a human should
look at first.
