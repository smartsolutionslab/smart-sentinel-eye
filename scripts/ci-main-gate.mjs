#!/usr/bin/env node
// May this commit go to main? Only on a green verdict of a full run. Retargeting a pull request
// starts no CI, so the verdict it brings along can be a selective one.
//
//   GH_REPO=<owner/name> HEAD_SHA=<sha> node scripts/ci-main-gate.mjs

import { execFileSync } from 'node:child_process';
import { setTimeout as sleep } from 'node:timers/promises';
import { fileURLToPath } from 'node:url';

const GITHUB_ACTIONS_APP = 15368;
const POLL_MS = 30_000;
const DEADLINE_MS = 70 * 60_000;
// A run started by the same event may not be listed yet.
const LISTING_DELAY_MS = 60_000;

export function decide({ verdicts, isRunning }) {
  const newestFull = verdicts
    .filter((verdict) => verdict.mode === 'full')
    .sort((left, right) => Date.parse(right.completedAt) - Date.parse(left.completedAt))[0];
  if (newestFull?.conclusion === 'success') return { state: 'pass', reason: 'the newest full run on this commit is green' };
  if (isRunning) return { state: 'wait', reason: 'CI is still running on this commit' };
  return {
    state: 'fail',
    reason: newestFull ? 'the newest full run on this commit is not green' : 'there is no full run on this commit',
  };
}

function api(path, jq) {
  const lines = execFileSync('gh', ['api', '--paginate', path, '--jq', jq], { encoding: 'utf8' });
  return lines.split('\n').filter(Boolean).map((line) => JSON.parse(line));
}

function readCommit(repository, sha) {
  // Runs first: a run that ends between the two reads is then seen as running, never as missing.
  const running = api(
    `repos/${repository}/actions/workflows/ci.yml/runs?head_sha=${sha}&per_page=100`,
    '.workflow_runs[] | select(.status != "completed") | .id',
  );
  const checks = api(
    `repos/${repository}/commits/${sha}/check-runs?check_name=verdict&status=completed&filter=all&per_page=100`,
    `.check_runs[] | select(.app.id == ${GITHUB_ACTIONS_APP}) | {id, conclusion, completedAt: .completed_at}`,
  );
  const verdicts = checks.map(({ id, ...check }) => {
    const messages = api(`repos/${repository}/check-runs/${id}/annotations`, '.[].message | tojson').join('\n');
    return { ...check, mode: /^mode=(\w+)/m.exec(messages)?.[1] };
  });
  return { verdicts, isRunning: running.length > 0 };
}

async function main() {
  const { GH_REPO: repository, HEAD_SHA: sha } = process.env;
  const startedAt = Date.now();
  for (;;) {
    const decision = decide(readCommit(repository, sha));
    const elapsed = Date.now() - startedAt;
    const mayStillStart = decision.state === 'fail' && elapsed < LISTING_DELAY_MS;
    if (decision.state === 'pass') {
      console.log(`::notice title=main gate::${decision.reason}`);
      return;
    }
    if ((decision.state === 'fail' && !mayStillStart) || elapsed > DEADLINE_MS) {
      console.log(`::error title=main gate::${decision.reason}. Run the CI workflow by hand on this branch, then re-run this check.`);
      process.exitCode = 1;
      return;
    }
    await sleep(POLL_MS);
  }
}

if (process.argv[1] === fileURLToPath(import.meta.url)) await main();
