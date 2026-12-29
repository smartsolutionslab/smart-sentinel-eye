#!/usr/bin/env node
// Spec 506: the one verdict over every job's outcome. A job the bucket did not
// select is skipped on purpose and is green; a job the bucket expected must
// have succeeded. Input arrives as NEEDS_JSON (toJSON(needs)) and BUCKET.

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
const EXPECTED_BY_BUCKET = { backend: ['backend'], full: GATED_JOBS };

function failureReason(result, failedJobs) {
  if (result === 'cancelled') {
    return failedJobs.length > 0 ? `cancelled after ${failedJobs.join(', ')} failed` : 'no verdict: cancelled';
  }
  return result === 'skipped' ? 'skipped' : 'failure';
}

// Every need except `changes` is judged, so a job added to `verdict.needs` gates the run without
// a change here. A job the script does not know is expected: anything but success is red.
export function decide({ bucket, needs, failedJobs = [] }) {
  const expected = EXPECTED_BY_BUCKET[bucket];
  const mode = bucket === 'full' ? 'full' : 'selective';
  if (expected === undefined || needs?.changes?.result !== 'success') {
    return { red: true, mode, notSelected: [], failures: [{ job: 'changes', reason: 'selection not computed' }] };
  }

  const notSelected = GATED_JOBS.filter((job) => !expected.includes(job)).map((job) => ({
    job,
    reason: `not selected: bucket ${bucket}`,
  }));
  const jobs = [...GATED_JOBS, ...Object.keys(needs).filter((job) => job !== 'changes' && !GATED_JOBS.includes(job))];
  const failures = [];
  for (const job of jobs) {
    const result = needs[job]?.result ?? 'skipped';
    const isExpected = expected.includes(job) || !GATED_JOBS.includes(job);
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

// What the selector would have run, beside what happened. It never changes the verdict.
function renderShadow({ mode, reason, jobs, partial = {} }, { failures }, needs) {
  const failed = failures.filter((entry) => entry.reason === 'failure').map((entry) => entry.job);
  const unfinished = jobs.filter((job) => !failed.includes(job) && needs?.[job]?.result !== 'success');
  const unclear = failed.filter((job) => job in partial);
  const missed = failed.filter((job) => !jobs.includes(job));
  let verdict = missed.length > 0 ? undefined : 'would be green';
  if (unfinished.length > 0) verdict = `no would-be verdict, ${unfinished.join(', ')} did not finish`;
  if (unclear.length > 0) verdict = undefined;
  if (failed.some((job) => jobs.includes(job) && !(job in partial))) verdict = 'would be red';

  const lines = [`${mode} (${reason}), would run ${jobs.join(', ')}`];
  if (verdict) lines.push(verdict);
  for (const job of unclear) lines.push(`${job} would run only ${partial[job]}: check by hand whether the failure lies in it`);
  if (missed.length > 0) lines.push(`would have missed ${missed.join(', ')}`);
  return `\nThe selector runs in shadow and decides nothing:\n\n${lines.map((line) => `- shadow: ${line}\n`).join('')}`;
}

function readJson(raw) {
  try {
    return JSON.parse(raw ?? '');
  } catch {
    return undefined;
  }
}

function main() {
  const needs = readJson(process.env.NEEDS_JSON);
  const decision = decide({
    bucket: process.env.BUCKET,
    needs,
    failedJobs: (process.env.FAILED_JOBS ?? '').split(',').map((job) => job.trim()).filter(Boolean),
  });
  const shadow = readJson(process.env.SHADOW_JSON);
  const summary = renderSummary(decision) + (Array.isArray(shadow?.jobs) ? renderShadow(shadow, decision, needs) : '');
  if (process.env.GITHUB_STEP_SUMMARY) appendFileSync(process.env.GITHUB_STEP_SUMMARY, summary);
  else process.stdout.write(summary);
  const notSelected = decision.notSelected.map((entry) => entry.job).join(',') || 'none';
  console.log(`::notice title=verdict::mode=${decision.mode} not-selected=${notSelected}`);
  process.exit(decision.red ? 1 : 0);
}

if (process.argv[1] === fileURLToPath(import.meta.url)) main();
