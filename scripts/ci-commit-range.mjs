#!/usr/bin/env node
// Spec 506: on a push or schedule run the verdict summary names the commits the run covers,
// since the last green full run. Best effort: a failed lookup prints `unknown` and exits 0.

import { spawnSync } from 'node:child_process';
import { appendFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

const PREFIX = 'Commits since the last green full run: ';
export const FULL_EVENTS = ['push', 'schedule', 'workflow_dispatch'];
const short = (sha) => String(sha).slice(0, 7);

export function commitRange({ runs, headSha }) {
  try {
    const baseline = (Array.isArray(runs) ? runs : [])
      .filter((run) => run?.conclusion === 'success' && FULL_EVENTS.includes(run.event) && run.headSha && run.headSha !== headSha)
      .sort((left, right) => Date.parse(right.createdAt) - Date.parse(left.createdAt))[0];
    return baseline && headSha ? `${short(baseline.headSha)}..${short(headSha)}` : 'unknown';
  } catch {
    return 'unknown';
  }
}

export const commitRangeLine = (input) => `${PREFIX}${commitRange(input)}`;

function lookupRuns() {
  const branch = process.env.GITHUB_REF_NAME;
  if (!branch) return undefined;
  const args = ['run', 'list', '--workflow', 'ci.yml', '--branch', branch, '--limit', '100', '--json', 'databaseId,headSha,conclusion,event,createdAt'];
  if (process.env.GITHUB_REPOSITORY) args.push('--repo', process.env.GITHUB_REPOSITORY);
  const result = spawnSync('gh', args, { encoding: 'utf8' });
  if (result.status !== 0) return undefined;
  try {
    return JSON.parse(result.stdout);
  } catch {
    return undefined;
  }
}

function main() {
  const line = commitRangeLine({ runs: lookupRuns(), headSha: process.env.HEAD_SHA });
  if (process.env.GITHUB_STEP_SUMMARY) appendFileSync(process.env.GITHUB_STEP_SUMMARY, `${line}\n`);
  else console.log(line);
}

if (process.argv[1] === fileURLToPath(import.meta.url)) main();
