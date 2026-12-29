#!/usr/bin/env node
// Is develop green? Reads the `verdict` job of its last finished full run, and gives a first failure its
// one re-run (ADR-0194). States: green, rerunning, red, unknown.
//
//   node scripts/ci-develop-status.mjs [--json] [--branch <name>]

import { spawnSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import { FULL_EVENTS, commitRange } from './ci-commit-range.mjs';

const RUN_FIELDS = 'databaseId,headSha,conclusion,status,event,createdAt,attempt,url';
const PASSED = ['success', 'skipped'];
const REPORT_ONLY = /report-only/;

function gh(...args) {
  const { status, stdout, stderr, error } = spawnSync('gh', args, { encoding: 'utf8' });
  if (status !== 0) throw new Error(`gh ${args.slice(0, 2).join(' ')}: ${(stderr || error?.message || 'failed').trim()}`);
  return stdout;
}

// A newer first attempt that is still running has no answer yet, so the last finished run stands.
// A run on its second attempt is the re-run itself.
const isReRunning = (run) => run.status !== 'completed' && run.attempt > 1;

function latestRun(runs) {
  return runs
    .filter((run) => FULL_EVENTS.includes(run.event))
    .filter((run) => isReRunning(run) || (run.status === 'completed' && run.conclusion !== 'cancelled'))
    .sort((left, right) => Date.parse(right.createdAt) - Date.parse(left.createdAt))[0];
}

function readStatus(branch) {
  const runs = JSON.parse(gh('run', 'list', '--workflow', 'ci.yml', '--branch', branch, '--limit', '100', '--json', RUN_FIELDS));
  const run = latestRun(runs);
  if (!run) return { state: 'unknown', reason: 'no finished full run found' };

  const found = {
    run: { id: run.databaseId, attempt: run.attempt, event: run.event, headSha: run.headSha, url: run.url },
    commits: commitRange({ runs, headSha: run.headSha }),
  };
  if (isReRunning(run)) return { state: 'rerunning', ...found, failingJobs: [] };

  const { jobs } = JSON.parse(gh('run', 'view', String(run.databaseId), '--json', 'jobs'));
  const verdict = jobs.find((job) => job.name === 'verdict');
  if (!verdict) return { state: 'unknown', reason: 'the run has no verdict job', ...found };
  // Not the run's own conclusion: a failed report-only job fails the run too.
  if (verdict.conclusion === 'success') return { state: 'green', ...found, failingJobs: [] };

  const failingJobs = jobs
    .filter((job) => job !== verdict && !PASSED.includes(job.conclusion) && !REPORT_ONLY.test(job.name))
    .map((job) => job.name);
  if (run.attempt > 1) return { state: 'red', ...found, failingJobs };

  try {
    gh('run', 'rerun', String(run.databaseId), '--failed');
  } catch (error) {
    return { state: 'unknown', reason: `the re-run did not start: ${error.message}`, ...found, failingJobs };
  }
  return { state: 'rerunning', ...found, failingJobs };
}

function developStatus(branch) {
  try {
    return { branch, ...readStatus(branch) };
  } catch (error) {
    return { branch, state: 'unknown', reason: error.message };
  }
}

function main(args) {
  const branchAt = args.indexOf('--branch');
  const status = developStatus(branchAt === -1 ? 'develop' : args[branchAt + 1]);
  if (args.includes('--json')) {
    console.log(JSON.stringify(status, null, 2));
    return;
  }
  console.log(`${status.branch}: ${status.state}`);
  if (status.reason) console.log(`reason: ${status.reason}`);
  if (status.run) console.log(`run: ${status.run.url} (${status.run.event}, attempt ${status.run.attempt})`);
  for (const job of status.failingJobs ?? []) console.log(`failing: ${job}`);
  if (status.commits) console.log(`commits since the last green full run: ${status.commits}`);
}

if (process.argv[1] === fileURLToPath(import.meta.url)) main(process.argv.slice(2));
