#!/usr/bin/env node
// Compares the request logs of two CI runs and reports, per test, whether the requests it sent changed.
//
//   node scripts/request-log-compare.mjs <base-dir> <slice-dir> [--out <dir>]
//   node scripts/request-log-compare.mjs --runs <base-run> <slice-run> [--out <dir>]
//   node scripts/request-log-compare.mjs --pr <number> [--out <dir>]
//
// --pr reads the noise register and the wire files at the pull request's head; the other modes read this checkout's.
//
// Exit codes: 0 clean, 1 a test is different, 2 incomplete (a test did not pass, an input is missing or malformed).

import { mkdirSync, mkdtempSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

import { downloadRuns, exportRules, resolvePullRequest } from './request-log-runs.mjs';
import { compareAll } from './request-log-classify.mjs';
import { readRun } from './request-log-read.mjs';
import { NOISE_REGISTER, WIRE_DIRECTORY, loadNoiseRegister, loadWires } from './request-log-inputs.mjs';

export const OUTCOMES = ['identical', 'register', 'allowed', 'different', 'incomplete', 'new', 'unlogged'];

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const defaultRegister = path.join(root, NOISE_REGISTER);
const defaultWires = path.join(root, WIRE_DIRECTORY);
const MAX_SUMMARY_DIFF_LINES = 20;

export function compareRuns(baseDirectory, sliceDirectory, options = {}) {
  const register = loadNoiseRegister(options.noiseRegister ?? defaultRegister);
  const wires = loadWires(options.wireDirectory ?? defaultWires);
  const base = readRun(baseDirectory);
  const slice = readRun(sliceDirectory);
  const labels = { base: options.labels?.base ?? baseDirectory, slice: options.labels?.slice ?? sliceDirectory };

  const tests = compareAll(base, slice, { register, wires });

  const counts = Object.fromEntries(OUTCOMES.map((outcome) => [outcome, 0]));
  for (const entry of tests) counts[entry.outcome] += 1;
  const problems = [...base.problems.map((p) => `base: ${p}`), ...slice.problems.map((p) => `slice: ${p}`)];

  let exitCode = 0;
  if (counts.different > 0) exitCode = 1;
  else if (counts.incomplete > 0 || problems.length > 0) exitCode = 2;

  return { labels, tests, counts, problems, exitCode, provenance: options.provenance ?? [] };
}

function describe(entry) {
  const invocation = entry.invocation === undefined ? '' : ` (invocation ${entry.invocation})`;
  return `${entry.test}${invocation}`;
}

export function summarise(result) {
  const lines = [
    `Request-log comparison, base ${result.labels.base}, slice ${result.labels.slice}.`,
    '',
    ...result.provenance,
    ...(result.provenance.length > 0 ? [''] : []),
    '| outcome | tests |',
    '|---|---|',
    ...OUTCOMES.map((outcome) => `| ${outcome} | ${result.counts[outcome]} |`),
    '',
  ];
  for (const problem of result.problems) lines.push(`Input problem, ${problem}`, '');

  for (const entry of result.tests.filter((candidate) => candidate.outcome !== 'identical')) {
    lines.push(`## ${entry.outcome}: ${describe(entry)}`, '');
    if (entry.reason !== undefined) lines.push(entry.reason, '');
    for (const difference of entry.differences ?? []) lines.push(`- ${difference}`);
    if (entry.diff.length > 0) {
      lines.push('```diff', ...entry.diff.slice(0, MAX_SUMMARY_DIFF_LINES));
      if (entry.diff.length > MAX_SUMMARY_DIFF_LINES) lines.push(`... ${entry.diff.length - MAX_SUMMARY_DIFF_LINES} more in diff.txt`);
      lines.push('```');
    }
    lines.push('');
  }
  return `${lines.join('\n')}\n`;
}

export function fullDiff(result) {
  return result.tests
    .filter((entry) => entry.outcome !== 'identical')
    .map((entry) => [`=== ${entry.outcome}: ${describe(entry)}`, ...(entry.reason === undefined ? [] : [entry.reason]), ...entry.diff].join('\n'))
    .join('\n\n');
}

function parseArguments(argv) {
  const parsed = { positional: [], out: undefined, mode: 'directories' };
  for (let index = 0; index < argv.length; index += 1) {
    const argument = argv[index];
    if (argument === '--out') parsed.out = argv[++index];
    else if (argument === '--runs') parsed.mode = 'runs';
    else if (argument === '--pr') parsed.mode = 'pr';
    else if (argument === '--noise-register') parsed.noiseRegister = argv[++index];
    else if (argument === '--wire-directory') parsed.wireDirectory = argv[++index];
    else parsed.positional.push(argument);
  }
  return parsed;
}

async function main(argv) {
  const parsed = parseArguments(argv);
  const out = parsed.out ?? mkdtempSync(path.join(tmpdir(), 'request-log-compare-'));
  mkdirSync(out, { recursive: true });

  let baseDirectory = parsed.positional[0];
  let sliceDirectory = parsed.positional[1];
  let labels;
  let provenance;
  let rules = {};
  if (parsed.mode === 'pr') {
    const { head, baseRun, sliceRun, notes } = await resolvePullRequest(parsed.positional[0]);
    rules = exportRules(head, out);
    notes.push(`Noise register and wire files read at ${head}.`);
    ({ baseDirectory, sliceDirectory, labels, provenance } = downloadRuns(baseRun, sliceRun, out, notes));
  } else if (parsed.mode === 'runs') {
    ({ baseDirectory, sliceDirectory, labels, provenance } = downloadRuns(parsed.positional[0], parsed.positional[1], out));
  }
  if (baseDirectory === undefined || sliceDirectory === undefined) {
    throw new Error('usage: request-log-compare.mjs <base-dir> <slice-dir> | --runs <base> <slice> | --pr <number> [--out <dir>]');
  }

  const result = compareRuns(baseDirectory, sliceDirectory, {
    noiseRegister: parsed.noiseRegister ?? rules.noiseRegister,
    wireDirectory: parsed.wireDirectory ?? rules.wireDirectory,
    labels,
    provenance,
  });
  const diffPath = path.join(out, 'diff.txt');
  writeFileSync(diffPath, `${fullDiff(result)}\n`);
  process.stdout.write(`${summarise(result)}\nFull diff: ${diffPath}\n`);
  return result.exitCode;
}

const isMainModule = process.argv[1] !== undefined && import.meta.url === pathToFileURL(process.argv[1]).href;

if (isMainModule) {
  main(process.argv.slice(2)).then(
    (code) => process.exit(code),
    (error) => {
      process.stderr.write(`${error.message}\n`);
      process.exit(error.exitCode ?? 2);
    },
  );
}
