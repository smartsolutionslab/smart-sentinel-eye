#!/usr/bin/env node
// Spec 506: rewrites e2e/ci-shards/durations.json from a run's four
// `playwright-report-N-of-4` artifacts (14-day retention). Run by hand; no CI
// job writes the file.
//
//   node scripts/e2e-durations-refresh.mjs --run <run-id> [--out e2e/ci-shards/durations.json]

import { execFileSync } from 'node:child_process';
import { mkdtempSync, readdirSync, readFileSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const DEPENDENCY_PROJECTS = new Set(['seed', 'cleanup']);

function sumAttempts(suites, totals = new Map()) {
  for (const suite of suites ?? []) {
    for (const spec of suite.specs ?? []) {
      for (const test of spec.tests ?? []) {
        const key = `${test.projectName} › ${spec.file}`;
        const milliseconds = (test.results ?? []).reduce((sum, result) => sum + (result.duration ?? 0), 0);
        totals.set(key, (totals.get(key) ?? 0) + milliseconds);
      }
    }
    sumAttempts(suite.suites, totals);
  }
  return totals;
}

const toSeconds = (milliseconds) => Math.round(milliseconds / 100) / 10;

export function buildDurations({ reports, run, date }) {
  const files = {};
  const dependencies = { cleanup: 0, seed: 0 };
  for (const report of reports) {
    const perReportDependency = { cleanup: 0, seed: 0 };
    for (const [key, milliseconds] of sumAttempts(report.suites)) {
      const project = key.split(' › ')[0];
      if (DEPENDENCY_PROJECTS.has(project)) perReportDependency[project] += milliseconds;
      else files[key] = (files[key] ?? 0) + milliseconds;
    }
    // Every shard runs the dependency once; the longest observation stands for it.
    for (const project of DEPENDENCY_PROJECTS) {
      dependencies[project] = Math.max(dependencies[project], perReportDependency[project]);
    }
  }
  return {
    dependencies: { cleanup: toSeconds(dependencies.cleanup), seed: toSeconds(dependencies.seed) },
    files: Object.fromEntries(Object.entries(files).map(([key, milliseconds]) => [key, toSeconds(milliseconds)])),
    source: { run, date },
  };
}

function sortKeys(value) {
  if (Array.isArray(value) || value === null || typeof value !== 'object') return value;
  return Object.fromEntries(
    Object.keys(value)
      .sort()
      .map((key) => [key, sortKeys(value[key])]),
  );
}

export function serialiseDurations(data) {
  return `${JSON.stringify(sortKeys(data), null, 2)}\n`;
}

function findReports(directory) {
  return readdirSync(directory, { recursive: true })
    .filter((entry) => path.basename(entry) === 'e2e-report.json')
    .map((entry) => JSON.parse(readFileSync(path.join(directory, entry), 'utf8')));
}

function main(argv) {
  const option = (name) => (argv.includes(`--${name}`) ? argv[argv.indexOf(`--${name}`) + 1] : undefined);
  const run = option('run');
  if (run === undefined) {
    console.error('usage: e2e-durations-refresh.mjs --run <run-id> [--out <file>]');
    process.exit(2);
  }
  const directory = mkdtempSync(path.join(tmpdir(), 'e2e-durations-'));
  execFileSync('gh', ['run', 'download', run, '--pattern', 'playwright-report-*-of-4', '--dir', directory], {
    stdio: 'inherit',
  });
  const reports = findReports(directory);
  if (reports.length === 0) {
    console.error(`run ${run} has no e2e-report.json in its playwright-report artifacts (expired?)`);
    process.exit(1);
  }
  const date = new Date().toISOString().slice(0, 10);
  const out = option('out') ?? 'e2e/ci-shards/durations.json';
  writeFileSync(out, serialiseDurations(buildDurations({ reports, run, date })));
  console.log(`wrote ${out} from ${reports.length} reports of run ${run}`);
}

if (process.argv[1] === fileURLToPath(import.meta.url)) main(process.argv.slice(2));
