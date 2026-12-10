#!/usr/bin/env node
// Spec 506: duration-balanced e2e shards. Whole spec files are the unit
// (`fullyParallel: false`), assigned by longest-processing-time first.
// Playwright adds the `seed` and `cleanup` dependency projects itself, so they
// are never written into a list; they are only charged to the shards that need
// them. Entries are file-level: `[<project>] › <file>`.
//
//   e2e-shard-plan.mjs plan   --report <list.json> --durations <durations.json> --out <dir> [--shards 4]
//   e2e-shard-plan.mjs check  --plan <shard-N.list> --listing <--list output>
//   e2e-shard-plan.mjs verify --full <--list output> --shard <plan>:<listing> …

import { mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const DEPENDENCY_PROJECTS = new Set(['seed', 'cleanup']);
const SEEDED_PROJECTS = new Set(['kiosk', 'wall']);
const LISTING_LINE = /^\s*\[([^\]]+)\] › (.+?):\d+:\d+ › /;
const ENTRY_LINE = /^\[([^\]]+)\] › (.+)$/;

const entryOf = (project, file) => `[${project}] › ${file}`;
const durationKeyOf = (project, file) => `${project} › ${file}`;

function collectFiles(suites, files = new Map()) {
  for (const suite of suites ?? []) {
    for (const spec of suite.specs ?? []) {
      for (const test of spec.tests ?? []) {
        const entry = entryOf(test.projectName, spec.file);
        const known = files.get(entry) ?? { project: test.projectName, file: spec.file, tests: 0 };
        known.tests += 1;
        files.set(entry, known);
      }
    }
    collectFiles(suite.suites, files);
  }
  return files;
}

function median(values) {
  if (values.length === 0) return 0;
  const sorted = [...values].sort((left, right) => left - right);
  const middle = Math.floor(sorted.length / 2);
  return sorted.length % 2 === 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
}

export function planShards({ report, durations, shards = 4 }) {
  const primaries = [...collectFiles(report.suites).values()]
    .filter((file) => !DEPENDENCY_PROJECTS.has(file.project))
    .sort((left, right) => entryOf(left.project, left.file).localeCompare(entryOf(right.project, right.file), 'en'));

  const known = primaries
    .map((file) => durations.files[durationKeyOf(file.project, file.file)])
    .filter((seconds) => seconds !== undefined);
  const fallback = median(known);
  const weighed = primaries
    .map((file) => ({
      ...file,
      entry: entryOf(file.project, file.file),
      seconds: durations.files[durationKeyOf(file.project, file.file)] ?? fallback,
    }))
    .sort((left, right) => right.seconds - left.seconds || left.entry.localeCompare(right.entry, 'en'));

  const { seed = 0, cleanup = 0 } = durations.dependencies ?? {};
  const buckets = Array.from({ length: shards }, () => ({ entries: [], tests: 0, seconds: cleanup, seeded: false }));
  for (const file of weighed) {
    const needsSeed = SEEDED_PROJECTS.has(file.project);
    const costIn = (bucket) => file.seconds + (needsSeed && !bucket.seeded ? seed : 0);
    let best = buckets[0];
    for (const bucket of buckets) {
      const better =
        bucket.seconds + costIn(bucket) < best.seconds + costIn(best) ||
        (bucket.seconds + costIn(bucket) === best.seconds + costIn(best) &&
          bucket.entries.length < best.entries.length);
      if (better) best = bucket;
    }
    best.seconds += costIn(best);
    best.seeded ||= needsSeed;
    best.entries.push(file.entry);
    best.tests += file.tests;
  }

  return {
    shards: buckets.map(({ entries, tests, seconds }) => ({
      entries: entries.sort((left, right) => left.localeCompare(right, 'en')),
      tests,
      seconds,
    })),
  };
}

export function formatShardList(shard) {
  return `${shard.entries.join('\n')}\n`;
}

function parseListing(listing) {
  const entries = new Set();
  for (const line of listing.split('\n')) {
    const match = LISTING_LINE.exec(line);
    if (match) entries.add(entryOf(match[1], match[2]));
  }
  return entries;
}

const isPrimary = (entry) => !DEPENDENCY_PROJECTS.has(ENTRY_LINE.exec(entry)?.[1]);

export function checkShard({ planned, listing }) {
  const listed = parseListing(listing);
  if (listed.size === 0) return { ok: false, problems: ['the Playwright listing is empty'] };

  const plannedSet = new Set(planned);
  const problems = [
    ...planned.filter((entry) => !listed.has(entry)).map((entry) => `missing from the listing: ${entry}`),
    ...[...listed]
      .filter((entry) => isPrimary(entry) && !plannedSet.has(entry))
      .map((entry) => `unknown to the plan: ${entry}`),
  ];
  return { ok: problems.length === 0, problems };
}

export function verifyPlan({ full, shards }) {
  const problems = [];
  const fullPrimaries = [...parseListing(full)].filter(isPrimary);
  const seen = new Map();
  shards.forEach((shard, index) => {
    const label = `shard ${index + 1}`;
    for (const entry of shard.entries) seen.set(entry, [...(seen.get(entry) ?? []), label]);
    if (shard.entries.length >= fullPrimaries.length) {
      problems.push(`${label} is not smaller than the full set (${shard.entries.length} of ${fullPrimaries.length})`);
    }
    for (const problem of checkShard({ planned: shard.entries, listing: shard.listing }).problems) {
      problems.push(`${label}: ${problem}`);
    }
  });
  for (const entry of fullPrimaries) {
    if (!seen.has(entry)) problems.push(`gap: ${entry} is in no shard`);
  }
  for (const [entry, labels] of seen) {
    if (labels.length > 1) problems.push(`overlap: ${entry} is in ${labels.join(' and ')}`);
  }
  return { ok: problems.length === 0, problems };
}

function option(argv, name) {
  const at = argv.indexOf(`--${name}`);
  return at === -1 ? undefined : argv[at + 1];
}

function options(argv, name) {
  return argv.flatMap((argument, at) => (argument === `--${name}` ? [argv[at + 1]] : []));
}

const readLines = (file) =>
  readFileSync(file, 'utf8')
    .split('\n')
    .filter((line) => line.trim() !== '');

function report(result, success) {
  if (result.ok) {
    console.log(success);
    return;
  }
  for (const problem of result.problems) console.error(problem);
  process.exit(1);
}

function main([command, ...argv]) {
  if (command === 'plan') {
    const shards = Number(option(argv, 'shards') ?? 4);
    const out = option(argv, 'out');
    const plan = planShards({
      report: JSON.parse(readFileSync(option(argv, 'report'), 'utf8')),
      durations: JSON.parse(readFileSync(option(argv, 'durations'), 'utf8')),
      shards,
    });
    mkdirSync(out, { recursive: true });
    plan.shards.forEach((shard, index) => {
      writeFileSync(path.join(out, `shard-${index + 1}.list`), formatShardList(shard));
      console.log(
        `shard ${index + 1}: ${shard.entries.length} files, ${shard.tests} tests, ~${Math.round(shard.seconds)}s`,
      );
    });
  } else if (command === 'check') {
    const result = checkShard({
      planned: readLines(option(argv, 'plan')),
      listing: readFileSync(option(argv, 'listing'), 'utf8'),
    });
    report(result, 'the shard list matches the Playwright listing');
  } else if (command === 'verify') {
    const result = verifyPlan({
      full: readFileSync(option(argv, 'full'), 'utf8'),
      shards: options(argv, 'shard').map((pair) => {
        const [plan, listing] = pair.split(':');
        return { entries: readLines(plan), listing: readFileSync(listing, 'utf8') };
      }),
    });
    report(result, 'the shards partition the full set');
  } else {
    console.error('usage: e2e-shard-plan.mjs plan|check|verify …');
    process.exit(2);
  }
}

if (process.argv[1] === fileURLToPath(import.meta.url)) main(process.argv.slice(2));
