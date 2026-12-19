// The part of the comparison that needs GitHub: choosing the two CI runs and downloading their artifacts.
// Not exercised by the tests, which compare directories; it needs real runs.

import { execFileSync } from 'node:child_process';
import { mkdirSync } from 'node:fs';
import path from 'node:path';
import { setTimeout as sleep } from 'node:timers/promises';

const WORKFLOW = 'ci.yml';
const ARTIFACTS = 'integration-test-results-*';
const BASE_BRANCH_PREFIX = 'ci-base/534-';
const POLL_MILLISECONDS = 15_000;

const run = (command, args) => execFileSync(command, args, { encoding: 'utf8', stdio: ['ignore', 'pipe', 'inherit'] }).trim();
const gh = (...args) => run('gh', args);
const git = (...args) => run('git', args);
const listRuns = (...filters) =>
  JSON.parse(gh('run', 'list', '--workflow', WORKFLOW, ...filters, '--json', 'databaseId,event,conclusion', '--limit', '20'));

export function downloadRuns(baseRun, sliceRun, out) {
  const baseDirectory = path.join(out, 'base');
  const sliceDirectory = path.join(out, 'slice');
  for (const [runId, directory] of [[baseRun, baseDirectory], [sliceRun, sliceDirectory]]) {
    mkdirSync(directory, { recursive: true });
    gh('run', 'download', String(runId), '--pattern', ARTIFACTS, '--dir', directory);
  }
  return { baseDirectory, sliceDirectory, labels: { base: `run ${baseRun}`, slice: `run ${sliceRun}` } };
}

function fullRunOf(commit) {
  const runs = listRuns('--commit', commit, '--status', 'success');
  return runs.find((candidate) => ['push', 'schedule', 'workflow_dispatch'].includes(candidate.event))?.databaseId;
}

async function dispatchBaseRun(parent, number) {
  const branch = `${BASE_BRANCH_PREFIX}${number}`;
  git('push', 'origin', `${parent}:refs/heads/${branch}`);
  try {
    gh('workflow', 'run', WORKFLOW, '--ref', branch);
    let dispatched;
    while (dispatched === undefined) {
      await sleep(POLL_MILLISECONDS);
      dispatched = listRuns('--branch', branch, '--event', 'workflow_dispatch')[0]?.databaseId;
    }
    gh('run', 'watch', String(dispatched), '--exit-status');
    return dispatched;
  } finally {
    git('push', 'origin', '--delete', branch);
  }
}

/** Steps 1-3 of `--pr`: the slice run and the base run, dispatching a base run when none survives. */
export async function resolvePullRequest(number) {
  if (number === undefined) throw new Error('--pr needs a pull request number');

  const head = JSON.parse(gh('pr', 'view', number, '--json', 'headRefOid')).headRefOid;
  const parent = git('rev-parse', `${head}^`);
  git('fetch', 'origin', 'develop');
  if (parent !== git('rev-parse', 'origin/develop')) throw new Error('the pull request is not on the tip of develop: rebase first');

  const sliceRun = listRuns('--commit', head, '--event', 'pull_request', '--status', 'success')[0]?.databaseId;
  if (sliceRun === undefined) throw new Error(`no successful pull_request run of ${head}`);

  const baseRun = fullRunOf(parent) ?? (await dispatchBaseRun(parent, number));
  return { baseRun, sliceRun };
}
