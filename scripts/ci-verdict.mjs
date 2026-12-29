#!/usr/bin/env node
// The one verdict over every job's outcome (ADR-0194). A job the selection left out is skipped on
// purpose and is green; a job it expected must have succeeded. Input arrives as NEEDS_JSON
// (toJSON(needs)), and the selection is the outputs of its `changes` entry.

import { appendFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

const GATED_JOBS = [
  'backend',
  'frontend',
  'integration-shards',
  'integration-shard-coverage',
  'e2e-shards',
  'e2e-shard-coverage',
];
const E2E_JOBS = ['e2e-shards', 'e2e-shard-coverage'];
const BOOLEANS = ['true', 'false'];

// Each gated job this selection leaves out, with the reason; `undefined` when the selection cannot be read.
function leftOut({ mode, frontend, e2e, integration, integration_partition_guard: guard } = {}) {
  if (mode === 'full') return new Map();
  const readable = mode === 'selective' && ['none', 'selected', 'all'].includes(frontend) && BOOLEANS.includes(e2e) && ['none', 'contexts', 'all'].includes(integration) && BOOLEANS.includes(guard);
  if (!readable) return undefined;
  const skipped = new Map();
  if (frontend === 'none') skipped.set('frontend', 'no changed path reaches a frontend package');
  if (e2e === 'false') for (const job of E2E_JOBS) skipped.set(job, 'a browser cannot reach any changed path');
  if (integration === 'none') skipped.set('integration-shards', 'no changed path reaches an integration test');
  if (guard === 'false') skipped.set('integration-shard-coverage', 'no integration test file changed');
  return skipped;
}

function failureReason(result, failedJobs) {
  if (result === 'cancelled') {
    return failedJobs.length > 0 ? `cancelled after ${failedJobs.join(', ')} failed` : 'no verdict: cancelled';
  }
  return result === 'skipped' ? 'skipped' : 'failure';
}

// Every need except `changes` is judged, so a job added to `verdict.needs` gates the run without
// a change here. A job the script does not know is expected: anything but success is red.
export function decide({ needs, failedJobs = [] }) {
  const selection = needs?.changes?.outputs;
  const skipped = leftOut(selection);
  const mode = selection?.mode === 'full' ? 'full' : 'selective';
  if (skipped === undefined || needs.changes.result !== 'success') {
    return { red: true, mode, notSelected: [], failures: [{ job: 'changes', reason: 'selection not computed' }] };
  }

  const notSelected = GATED_JOBS.filter((job) => skipped.has(job)).map((job) => ({ job, reason: `not selected: ${skipped.get(job)}` }));
  const jobs = [...GATED_JOBS, ...Object.keys(needs).filter((job) => job !== 'changes' && !GATED_JOBS.includes(job))];
  const failures = [];
  for (const job of jobs) {
    const result = needs[job]?.result ?? 'skipped';
    const isExpected = !skipped.has(job);
    if (isExpected ? result !== 'success' : result === 'failure' || result === 'cancelled') {
      failures.push({ job, reason: failedJobs.includes(job) ? 'failure' : failureReason(result, failedJobs) });
    }
  }
  const rank = (entry) => (entry.reason === 'failure' && failedJobs.includes(entry.job) ? failedJobs.indexOf(entry.job) : failedJobs.length);
  failures.sort((left, right) => rank(left) - rank(right));
  return { red: failures.length > 0, mode, notSelected, failures };
}

export function renderSummary({ red, mode, notSelected, failures }) {
  const lines = [`## CI verdict: ${red ? 'red' : 'green'} (${mode})`, ''];
  for (const { job, reason } of failures) lines.push(`- ${job}: ${reason}`);
  for (const { job, reason } of notSelected) lines.push(`- ${job}: ${reason}`);
  return `${lines.join('\n')}\n`;
}

function readJson(raw) {
  try {
    return JSON.parse(raw ?? '');
  } catch {
    return undefined;
  }
}

function main() {
  const decision = decide({
    needs: readJson(process.env.NEEDS_JSON),
    failedJobs: (process.env.FAILED_JOBS ?? '').split(',').map((job) => job.trim()).filter(Boolean),
  });
  const summary = renderSummary(decision);
  if (process.env.GITHUB_STEP_SUMMARY) appendFileSync(process.env.GITHUB_STEP_SUMMARY, summary);
  else process.stdout.write(summary);
  const notSelected = decision.notSelected.map((entry) => entry.job).join(',') || 'none';
  console.log(`::notice title=verdict::mode=${decision.mode} not-selected=${notSelected}`);
  process.exit(decision.red ? 1 : 0);
}

if (process.argv[1] === fileURLToPath(import.meta.url)) main();
