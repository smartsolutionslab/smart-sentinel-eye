#!/usr/bin/env node
// Spec 506: what a CI run cost. `measureRun` is pure over the JSON of
// `gh run view --json jobs,createdAt,updatedAt,headSha` and that run's ci.yml;
// the CLI fetches both through `gh` and `git show` and prints.
//
//   node scripts/ci-run-metrics.mjs <run-id>… [--json]

import { execFileSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';

const MS_PER_MINUTE = 60_000;
const REPORT_ONLY = /report-only/i;

// Reads each top-level job's key, `name:` and `needs:` from the workflow text.
// Line-based on purpose: ci.yml is flat, and a YAML dependency is not worth it.
export function parseWorkflowJobs(workflow) {
  const jobs = [];
  let inJobs = false;
  let current;
  for (const line of workflow.split('\n')) {
    if (/^jobs:\s*$/.test(line)) {
      inJobs = true;
      continue;
    }
    if (!inJobs) continue;
    if (/^\S/.test(line) && line.trim() !== '') break;
    const key = /^ {2}([A-Za-z0-9_-]+):\s*$/.exec(line);
    if (key) {
      current = { key: key[1], name: key[1], needs: [] };
      jobs.push(current);
      continue;
    }
    if (current === undefined) continue;
    const name = /^ {4}name:\s*(.+?)\s*$/.exec(line);
    if (name) current.name = name[1].replace(/^(["'])(.*)\1$/, '$2');
    const needs = /^ {4}needs:\s*(.+?)\s*$/.exec(line);
    if (needs) {
      current.needs = needs[1]
        .replace(/^\[|\]$/g, '')
        .split(',')
        .map((entry) => entry.trim())
        .filter((entry) => entry !== '');
    }
  }
  return jobs;
}

function namePattern(name) {
  const escaped = name
    .split(/\$\{\{[^}]*\}\}/)
    .map((part) => part.replace(/[.*+?^${}()|[\]\\]/g, '\\$&'))
    .join('.+');
  return new RegExp(`^${escaped}$`);
}

function minutesOf(job) {
  if (job.conclusion === 'skipped' || job.startedAt.startsWith('0001')) return 0;
  const span = Date.parse(job.completedAt) - Date.parse(job.startedAt);
  return Number.isFinite(span) && span > 0 ? span / MS_PER_MINUTE : 0;
}

function roundToTenth(value) {
  return Math.round(value * 10) / 10;
}

export function measureRun({ run, workflow }) {
  const definitions = parseWorkflowJobs(workflow).map((definition) => ({
    ...definition,
    pattern: namePattern(definition.name),
  }));

  const byKey = {};
  let jobs = 0;
  let runnerMinutes = 0;
  for (const job of run.jobs) {
    if (job.conclusion === 'skipped') continue;
    const definition = definitions.find((candidate) => candidate.pattern.test(job.name));
    const minutes = minutesOf(job);
    if (!job.startedAt.startsWith('0001')) jobs += 1;
    runnerMinutes += minutes;
    if (definition === undefined) continue;
    const entry = (byKey[definition.key] ??= { instances: 0, minutes: 0 });
    entry.instances += 1;
    entry.minutes = Math.max(entry.minutes, minutes);
  }

  const memo = new Map();
  const finish = (key) => {
    if (memo.has(key)) return memo.get(key);
    const definition = definitions.find((candidate) => candidate.key === key);
    const before = Math.max(0, ...(definition?.needs ?? []).map(finish));
    const total = before + (byKey[key]?.minutes ?? 0);
    memo.set(key, total);
    return total;
  };
  // A job whose name says report-only cannot fail the build, so it is cost but not path.
  const gating = definitions.filter((definition) => !REPORT_ONLY.test(definition.name));
  const criticalPathMinutes = Math.max(0, ...gating.map((definition) => finish(definition.key)));

  const wallClockMinutes = (Date.parse(run.updatedAt) - Date.parse(run.createdAt)) / MS_PER_MINUTE;

  return {
    jobs,
    criticalPathMinutes: roundToTenth(criticalPathMinutes),
    wallClockMinutes: roundToTenth(wallClockMinutes),
    runnerMinutes: roundToTenth(runnerMinutes),
    byKey,
  };
}

function gh(args) {
  return execFileSync('gh', args, { encoding: 'utf8' });
}

function measureRunId(runId) {
  const run = JSON.parse(gh(['run', 'view', runId, '--json', 'jobs,createdAt,updatedAt,headSha']));
  const workflow = execFileSync('git', ['show', `${run.headSha}:.github/workflows/ci.yml`], { encoding: 'utf8' });
  return { runId, headSha: run.headSha, ...measureRun({ run, workflow }) };
}

function main(argv) {
  const json = argv.includes('--json');
  const runIds = argv.filter((argument) => !argument.startsWith('--'));
  if (runIds.length === 0) {
    console.error('usage: ci-run-metrics.mjs <run-id>… [--json]');
    process.exit(2);
  }
  const results = runIds.map(measureRunId);
  if (json) {
    console.log(JSON.stringify(results, null, 2));
    return;
  }
  for (const result of results) {
    console.log(
      `${result.runId}: ${result.jobs} jobs, critical path ${result.criticalPathMinutes.toFixed(1)} min, ` +
        `wall-clock ${result.wallClockMinutes.toFixed(1)} min, ${result.runnerMinutes.toFixed(1)} runner-minutes`,
    );
  }
}

if (process.argv[1] === fileURLToPath(import.meta.url)) main(process.argv.slice(2));
