// The part of the comparison that needs GitHub: choosing the two CI runs and downloading their artifacts.
// The tests drive it with stand-ins for gh and git (scripts/fixtures/request-log/).

import { execFileSync } from 'node:child_process';
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { setTimeout as sleep } from 'node:timers/promises';

import { NOISE_REGISTER, WIRE_DIRECTORY } from './request-log-inputs.mjs';

const WORKFLOW = 'ci.yml';
const SHARDS = [1, 2, 3, 4];
const ARTIFACT_NAMES = SHARDS.map((shard) => `integration-test-results-${shard}-of-4`);
const BASE_BRANCH_PREFIX = 'ci-base/534-';
const RUN_FIELDS = 'databaseId,event,conclusion,headSha,headBranch,createdAt';
const OWN_INPUTS = [/^tests\/Integration\.Tests\/Fixtures\/RequestLog\//, /^scripts\/request-log-[^/]*\.mjs$/];
const MAX_BUFFER = 1 << 28;

/** A refusal the caller should read, with the exit code it maps to. */
export class Refusal extends Error {
  constructor(message, exitCode) {
    super(message);
    this.exitCode = exitCode;
  }
}

const run = (command, args, options = {}) => execFileSync(command, args, { stdio: ['ignore', 'pipe', 'inherit'], maxBuffer: MAX_BUFFER, ...options });
const text = (command, args) => run(command, args, { encoding: 'utf8' }).trim();
const gh = (...args) => text('gh', args);
const git = (...args) => text('git', args);
const listRuns = (...filters) => JSON.parse(gh('run', 'list', '--workflow', WORKFLOW, ...filters, '--json', RUN_FIELDS, '--limit', '30'));
const readNumber = (name, fallback) => Number(process.env[name] ?? fallback);

/** The newest unexpired artifact of each integration name, or undefined when one name has none. */
function artifactsOfRun(runId) {
  const listing = JSON.parse(gh('api', `repos/{owner}/{repo}/actions/runs/${runId}/artifacts?per_page=100`));
  const chosen = new Map();
  for (const artifact of listing.artifacts) {
    if (artifact.expired || !ARTIFACT_NAMES.includes(artifact.name)) continue;
    const held = chosen.get(artifact.name);
    if (held === undefined || artifact.created_at > held.created_at) chosen.set(artifact.name, artifact);
  }
  return ARTIFACT_NAMES.every((name) => chosen.has(name)) ? chosen : undefined;
}

const isComplete = (runId) => artifactsOfRun(runId) !== undefined;
const succeeded = (candidate, sha) => candidate.conclusion === 'success' && candidate.headSha === sha;

function download(runId, directory, provenance, role) {
  const chosen = artifactsOfRun(runId);
  if (chosen === undefined) throw new Refusal(`run ${runId} has not all four integration artifacts, unexpired`, 2);
  mkdirSync(directory, { recursive: true });
  for (const name of ARTIFACT_NAMES) {
    const { id } = chosen.get(name);
    const archive = path.join(directory, `${name}.zip`);
    writeFileSync(archive, run('gh', ['api', `repos/{owner}/{repo}/actions/artifacts/${id}/zip`]));
    run('unzip', ['-q', archive, '-d', path.join(directory, name)]);
    rmSync(archive);
    provenance.push(`${role} ${name}: artifact ${id}`);
  }
}

export function downloadRuns(baseRun, sliceRun, out, notes = []) {
  mkdirSync(out, { recursive: true });
  const fresh = mkdtempSync(path.join(out, 'compare-'));
  const baseDirectory = path.join(fresh, 'base');
  const sliceDirectory = path.join(fresh, 'slice');
  const provenance = [...notes, `Downloaded to ${fresh}.`];
  download(baseRun, baseDirectory, provenance, `base run ${baseRun}`);
  download(sliceRun, sliceDirectory, provenance, `slice run ${sliceRun}`);
  return { baseDirectory, sliceDirectory, labels: { base: `run ${baseRun}`, slice: `run ${sliceRun}` }, provenance };
}

/** Copies the noise register and the wire files as committed at `commit`, so the local checkout does not matter. */
export function exportRules(commit, out) {
  const directory = mkdtempSync(path.join(out, 'rules-'));
  const wireFiles = git('ls-tree', '-r', '-z', '--name-only', '--full-tree', commit, '--', WIRE_DIRECTORY)
    .split('\0')
    .filter((file) => file.endsWith('.wire.json'));
  for (const file of [NOISE_REGISTER, ...wireFiles]) {
    const target = path.join(directory, file);
    mkdirSync(path.dirname(target), { recursive: true });
    writeFileSync(target, git('show', `${commit}:${file}`));
  }
  return { noiseRegister: path.join(directory, NOISE_REGISTER), wireDirectory: path.join(directory, WIRE_DIRECTORY) };
}

function fullRunOf(commit) {
  const candidates = listRuns('--commit', commit, '--status', 'success');
  return candidates.find(
    (candidate) => ['push', 'schedule', 'workflow_dispatch'].includes(candidate.event) && succeeded(candidate, commit) && isComplete(candidate.databaseId),
  )?.databaseId;
}

async function waitForDispatched(branch, tip, since) {
  const interval = readNumber('REQUEST_LOG_POLL_MILLISECONDS', 15_000);
  const limit = readNumber('REQUEST_LOG_POLL_LIMIT', 40);
  for (let poll = 0; poll < limit; poll += 1) {
    await sleep(interval);
    const found = listRuns('--branch', branch, '--event', 'workflow_dispatch').find(
      (candidate) => candidate.headSha === tip && Date.parse(candidate.createdAt) >= since,
    );
    if (found !== undefined) return found.databaseId;
  }
  throw new Refusal(`no workflow_dispatch run appeared on ${branch} after ${limit} polls`, 2);
}

async function dispatchBaseRun(tip, branch) {
  git('push', 'origin', `${tip}:refs/heads/${branch}`);
  try {
    const since = Date.now();
    gh('workflow', 'run', WORKFLOW, '--ref', branch);
    const dispatched = await waitForDispatched(branch, tip, since);
    gh('run', 'watch', String(dispatched), '--exit-status');
    return dispatched;
  } finally {
    git('push', 'origin', '--delete', branch);
  }
}

function refuseOwnInputs(tip, head) {
  const changed = git('diff', '--name-only', `${tip}..${head}`).split('\n').filter((file) => OWN_INPUTS.some((pattern) => pattern.test(file)));
  if (changed.length > 0) {
    throw new Refusal(`the slice changes the comparison's own inputs; split the PR:\n${changed.map((file) => `  ${file}`).join('\n')}`, 1);
  }
}

function sliceRunOf(head) {
  const found = listRuns('--commit', head).find(
    (candidate) => ['pull_request', 'workflow_dispatch'].includes(candidate.event) && succeeded(candidate, head) && isComplete(candidate.databaseId),
  );
  if (found === undefined) {
    throw new Refusal(`no successful run of ${head} with all four integration artifacts: dispatch a full run of the head`, 2);
  }
  return found.databaseId;
}

/** Steps 1-3 of `--pr`: the slice run and the base run, dispatching a base run when none survives. */
export async function resolvePullRequest(number) {
  if (number === undefined) throw new Refusal('--pr needs a pull request number', 2);

  const head = JSON.parse(gh('pr', 'view', number, '--json', 'headRefOid')).headRefOid;
  git('fetch', 'origin', 'develop');
  git('fetch', 'origin', `pull/${number}/head`);
  const tip = git('rev-parse', 'origin/develop');
  if (git('merge-base', head, 'origin/develop') !== tip) throw new Refusal('the pull request is not on the tip of develop: rebase first', 2);
  refuseOwnInputs(tip, head);

  const sliceRun = sliceRunOf(head);
  const existing = fullRunOf(tip);
  if (existing !== undefined) return { head, baseRun: existing, sliceRun, notes: [] };

  const branch = `${BASE_BRANCH_PREFIX}${number}`;
  const baseRun = await dispatchBaseRun(tip, branch);
  return { head, baseRun, sliceRun, notes: [`Base run dispatched on branch ${branch}.`] };
}
