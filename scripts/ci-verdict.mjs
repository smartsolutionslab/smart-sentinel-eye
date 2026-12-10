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

function failureReason(result) {
  return result === 'cancelled' ? 'no verdict: cancelled' : result === 'skipped' ? 'skipped' : 'failure';
}

export function decide({ bucket, needs }) {
  const expected = EXPECTED_BY_BUCKET[bucket];
  const mode = bucket === 'full' ? 'full' : 'selective';
  if (expected === undefined || needs?.changes?.result !== 'success') {
    return { red: true, mode, notSelected: [], failures: [{ job: 'changes', reason: 'selection not computed' }] };
  }

  const notSelected = GATED_JOBS.filter((job) => !expected.includes(job)).map((job) => ({
    job,
    reason: `not selected: bucket ${bucket}`,
  }));
  const failures = [];
  for (const job of GATED_JOBS) {
    const result = needs[job]?.result ?? 'skipped';
    const isExpected = expected.includes(job);
    if (isExpected ? result !== 'success' : result === 'failure' || result === 'cancelled') {
      failures.push({ job, reason: failureReason(result) });
    }
  }
  return { red: failures.length > 0, mode, notSelected, failures };
}

export function renderSummary({ red, mode, notSelected, failures }) {
  const lines = [`## CI verdict: ${red ? 'red' : 'green'} (${mode})`, ''];
  for (const { job, reason } of failures) lines.push(`- ${job}: ${reason}`);
  for (const { job, reason } of notSelected) lines.push(`- ${job}: ${reason}`);
  return `${lines.join('\n')}\n`;
}

function readNeeds(raw) {
  try {
    return JSON.parse(raw ?? '');
  } catch {
    return undefined;
  }
}

function main() {
  const decision = decide({ bucket: process.env.BUCKET, needs: readNeeds(process.env.NEEDS_JSON) });
  const summary = renderSummary(decision);
  if (process.env.GITHUB_STEP_SUMMARY) appendFileSync(process.env.GITHUB_STEP_SUMMARY, summary);
  else process.stdout.write(summary);
  const notSelected = decision.notSelected.map((entry) => entry.job).join(',') || 'none';
  console.log(`::notice title=verdict::mode=${decision.mode} not-selected=${notSelected}`);
  process.exit(decision.red ? 1 : 0);
}

if (process.argv[1] === fileURLToPath(import.meta.url)) main();
