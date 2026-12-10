// Spec 506 T008: the duration-balanced e2e shard planner (plan §9.2, §9.3).
//
//   planShards({ report, durations, shards = 4 }) -> { shards: [{ entries, tests, seconds }] }
//     report     `pnpm test:e2e --list --reporter=json` (suites -> specs -> tests[].projectName)
//     durations  { source, files: { '<project> › <file>': seconds }, dependencies: { seed, cleanup } }
//     entries    sorted file-level strings '[<project>] › <file>'; never seed or cleanup
//     tests      primary tests in the shard's files
//     seconds    the files' seconds, plus seed once if the shard holds a kiosk or wall
//                test, plus cleanup; a file with no data costs the median
//   formatShardList(shard) -> one entry per line, trailing newline
//   checkShard({ planned, listing }) / verifyPlan({ full, shards }) -> { ok, problems }
//     planned  the shard's entries; listing  text of `pnpm test:e2e --test-list <f> --list`

import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { mkdtempSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { fileURLToPath } from 'node:url';
import path from 'node:path';
import test from 'node:test';

const script = path.join(path.dirname(fileURLToPath(import.meta.url)), 'e2e-shard-plan.mjs');

async function load() {
  return import('./e2e-shard-plan.mjs');
}

// ---- builders ----------------------------------------------------------

const SEED_FILE = { project: 'seed', file: 'auth.setup.ts', tests: 1 };
const CLEANUP_FILE = { project: 'cleanup', file: 'archive.teardown.ts', tests: 1 };

function reportOf(files) {
  const suites = files.map(({ project, file, tests = 1 }) => ({
    title: file,
    file,
    specs: Array.from({ length: tests }, (_, index) => ({
      title: `test ${index + 1}`,
      file,
      tests: [{ projectName: project }],
    })),
  }));
  return { suites };
}

function withDependencies(files) {
  return [SEED_FILE, ...files, CLEANUP_FILE];
}

function durationsOf(files, dependencies = { seed: 0, cleanup: 0 }) {
  return { source: { run: '1', date: '2026-12-10' }, files, dependencies };
}

const key = (project, file) => `[${project}] › ${file}`;
const durationKey = (project, file) => `${project} › ${file}`;

function listingOf(files) {
  const lines = files.flatMap(({ project, file, tests = 1 }) =>
    Array.from({ length: tests }, (_, index) => `  [${project}] › ${file}:${10 + index}:5 › test ${index + 1}`),
  );
  return `Listing tests:\n${lines.join('\n')}\nTotal: ${lines.length} tests in ${files.length} files\n`;
}

const shardsOf = (plan) => plan.shards;
const allEntries = (plan) => shardsOf(plan).flatMap((shard) => shard.entries);

// ---- the planner -------------------------------------------------------

test('The_plan_is_deterministic_whatever_order_the_report_lists_files_in', async () => {
  const { planShards } = await load();
  const files = ['a', 'b', 'c', 'd', 'e', 'f'].map((name, index) => ({
    project: 'chromium',
    file: `${name}.spec.ts`,
    tests: 1 + (index % 3),
  }));
  const durations = durationsOf(
    Object.fromEntries(files.map((entry, index) => [durationKey('chromium', entry.file), 10 + index * 7])),
  );

  const first = planShards({ report: reportOf(withDependencies(files)), durations, shards: 4 });
  const second = planShards({ report: reportOf(withDependencies(files)), durations, shards: 4 });
  const reversed = planShards({ report: reportOf(withDependencies([...files].reverse())), durations, shards: 4 });

  assert.deepEqual(second, first);
  assert.deepEqual(reversed, first);
});

test('Every_primary_file_lands_in_exactly_one_shard_with_all_its_tests', async () => {
  const { planShards } = await load();
  const files = [
    { project: 'chromium', file: 'cameras.spec.ts', tests: 3 },
    { project: 'chromium', file: 'layouts.spec.ts', tests: 2 },
    { project: 'kiosk', file: 'kiosk-identity.spec.ts', tests: 4 },
    { project: 'wall', file: 'wall-order.spec.ts', tests: 1 },
    { project: 'chromium', file: 'audit.spec.ts', tests: 1 },
  ];

  const plan = planShards({ report: reportOf(withDependencies(files)), durations: durationsOf({}), shards: 4 });

  assert.deepEqual([...allEntries(plan)].sort(), files.map((entry) => key(entry.project, entry.file)).sort());
  assert.equal(
    shardsOf(plan).reduce((sum, shard) => sum + shard.tests, 0),
    11,
  );
});

test('Each_shard_is_strictly_smaller_than_the_full_set', async () => {
  const { planShards } = await load();
  const files = ['a', 'b', 'c', 'd', 'e'].map((name) => ({ project: 'chromium', file: `${name}.spec.ts`, tests: 2 }));

  const plan = planShards({ report: reportOf(withDependencies(files)), durations: durationsOf({}), shards: 4 });

  for (const shard of shardsOf(plan)) {
    assert.ok(shard.entries.length < files.length, `a shard holds ${shard.entries.length} of ${files.length} files`);
    assert.ok(shard.tests < 10);
  }
});

test('Balance_is_within_1_15_where_it_is_achievable', async () => {
  const { planShards } = await load();
  const seconds = [60, 60, 60, 60, 40, 40, 40, 40, 20, 20, 20, 20];
  const files = seconds.map((_, index) => ({ project: 'chromium', file: `spec-${index}.spec.ts` }));
  const durations = durationsOf(
    Object.fromEntries(files.map((entry, index) => [durationKey('chromium', entry.file), seconds[index]])),
  );

  const plan = planShards({ report: reportOf(withDependencies(files)), durations, shards: 4 });

  const totals = shardsOf(plan).map((shard) => shard.seconds);
  const mean = totals.reduce((sum, value) => sum + value, 0) / totals.length;
  assert.ok(Math.max(...totals) / mean <= 1.15, `shard seconds ${totals.join(', ')}`);
});

test('Seed_is_charged_once_to_each_shard_holding_a_kiosk_or_wall_test_and_cleanup_to_every_shard', async () => {
  const { planShards } = await load();
  const files = [
    { project: 'kiosk', file: 'kiosk-a.spec.ts' },
    { project: 'wall', file: 'wall-b.spec.ts' },
    { project: 'chromium', file: 'console-c.spec.ts' },
    { project: 'chromium', file: 'console-d.spec.ts' },
  ];
  const seconds = Object.fromEntries(files.map((entry) => [durationKey(entry.project, entry.file), 100]));
  const durations = durationsOf(seconds, { seed: 5, cleanup: 3 });

  const plan = planShards({ report: reportOf(withDependencies(files)), durations, shards: 2 });

  for (const shard of shardsOf(plan)) {
    const needsSeed = shard.entries.some((entry) => entry.startsWith('[kiosk]') || entry.startsWith('[wall]'));
    assert.equal(shard.seconds, shard.entries.length * 100 + (needsSeed ? 5 : 0) + 3);
  }
});

test('A_shard_with_both_a_kiosk_and_a_wall_test_is_charged_seed_once', async () => {
  const { planShards } = await load();
  const files = [
    { project: 'kiosk', file: 'kiosk-a.spec.ts' },
    { project: 'wall', file: 'wall-b.spec.ts' },
  ];
  const durations = durationsOf(
    { [durationKey('kiosk', 'kiosk-a.spec.ts')]: 10, [durationKey('wall', 'wall-b.spec.ts')]: 10 },
    { seed: 5, cleanup: 3 },
  );

  const plan = planShards({ report: reportOf(withDependencies(files)), durations, shards: 1 });

  assert.equal(plan.shards[0].seconds, 10 + 10 + 5 + 3);
});

test('A_file_with_no_data_is_charged_the_median_and_data_for_a_deleted_file_is_ignored', async () => {
  const { planShards } = await load();
  const files = ['d1', 'd2', 'd3', 'missing'].map((name) => ({ project: 'chromium', file: `${name}.spec.ts` }));
  const durations = durationsOf({
    [durationKey('chromium', 'd1.spec.ts')]: 10,
    [durationKey('chromium', 'd2.spec.ts')]: 20,
    [durationKey('chromium', 'd3.spec.ts')]: 30,
    [durationKey('chromium', 'deleted.spec.ts')]: 1000,
  });

  const plan = planShards({ report: reportOf(withDependencies(files)), durations, shards: 2 });

  assert.equal(
    shardsOf(plan).reduce((sum, shard) => sum + shard.seconds, 0),
    10 + 20 + 30 + 20,
  );
  assert.ok(!allEntries(plan).some((entry) => entry.includes('deleted')));
});

test('With_empty_data_the_result_is_still_a_partition', async () => {
  const { planShards } = await load();
  const files = ['a', 'b', 'c', 'd', 'e', 'f', 'g'].map((name) => ({ project: 'chromium', file: `${name}.spec.ts` }));

  const plan = planShards({
    report: reportOf(withDependencies(files)),
    durations: { source: { run: '0', date: '2026-12-10' }, files: {}, dependencies: { seed: 0, cleanup: 0 } },
    shards: 4,
  });

  assert.deepEqual([...allEntries(plan)].sort(), files.map((entry) => key(entry.project, entry.file)).sort());
});

test('Seed_and_cleanup_are_never_written_to_a_list', async () => {
  const { planShards, formatShardList } = await load();
  const files = [
    { project: 'kiosk', file: 'kiosk-a.spec.ts' },
    { project: 'chromium', file: 'b.spec.ts' },
  ];

  const plan = planShards({ report: reportOf(withDependencies(files)), durations: durationsOf({}), shards: 2 });
  const text = shardsOf(plan).map(formatShardList).join('');

  assert.doesNotMatch(text, /\[seed\]|\[cleanup\]|setup\.ts|teardown\.ts/);
});

test('Every_list_line_has_the_form_project_arrow_file', async () => {
  const { planShards, formatShardList } = await load();
  const files = [
    { project: 'kiosk', file: 'kiosk-a.spec.ts', tests: 2 },
    { project: 'wall', file: 'wall-b.spec.ts' },
    { project: 'chromium', file: 'b.spec.ts', tests: 3 },
  ];

  const plan = planShards({ report: reportOf(withDependencies(files)), durations: durationsOf({}), shards: 2 });

  for (const shard of shardsOf(plan)) {
    const text = formatShardList(shard);
    assert.ok(text.endsWith('\n'));
    for (const line of text.trimEnd().split('\n')) {
      assert.match(line, /^\[[a-z]+\] › [A-Za-z0-9._-]+\.spec\.ts$/);
    }
  }
});

// ---- check -------------------------------------------------------------

const PLANNED = [key('kiosk', 'kiosk-a.spec.ts'), key('chromium', 'b.spec.ts')];
const GOOD = [
  SEED_FILE,
  { project: 'kiosk', file: 'kiosk-a.spec.ts', tests: 2 },
  { project: 'chromium', file: 'b.spec.ts' },
  CLEANUP_FILE,
];

test('Check_passes_the_good_case_with_seed_and_cleanup_present', async () => {
  const { checkShard } = await load();
  const result = checkShard({ planned: PLANNED, listing: listingOf(GOOD) });
  assert.deepEqual(result, { ok: true, problems: [] });
});

test('Check_fails_on_a_missing_entry_and_names_it', async () => {
  const { checkShard } = await load();
  const listing = listingOf(GOOD.filter((entry) => entry.file !== 'b.spec.ts'));

  const result = checkShard({ planned: PLANNED, listing });

  assert.equal(result.ok, false);
  assert.ok(
    result.problems.some((problem) => /missing/i.test(problem) && problem.includes('[chromium] › b.spec.ts')),
    result.problems.join('\n'),
  );
});

test('Check_fails_on_an_unknown_primary_file_and_names_it', async () => {
  const { checkShard } = await load();
  const listing = listingOf([...GOOD, { project: 'chromium', file: 'extra.spec.ts' }]);

  const result = checkShard({ planned: PLANNED, listing });

  assert.equal(result.ok, false);
  assert.ok(
    result.problems.some((problem) => /unknown/i.test(problem) && problem.includes('[chromium] › extra.spec.ts')),
    result.problems.join('\n'),
  );
});

test('Check_fails_on_a_project_other_than_the_planned_ones_plus_seed_and_cleanup', async () => {
  const { checkShard } = await load();
  const listing = listingOf([...GOOD, { project: 'wall', file: 'kiosk-a.spec.ts' }]);

  const result = checkShard({ planned: PLANNED, listing });

  assert.equal(result.ok, false);
  assert.ok(
    result.problems.some((problem) => /unknown/i.test(problem) && problem.includes('[wall] › kiosk-a.spec.ts')),
    result.problems.join('\n'),
  );
});

test('Check_fails_on_an_empty_listing', async () => {
  const { checkShard } = await load();

  for (const listing of ['', 'Listing tests:\nTotal: 0 tests in 0 files\n']) {
    const result = checkShard({ planned: PLANNED, listing });
    assert.equal(result.ok, false);
    assert.ok(result.problems.length > 0);
  }
});

function runCheck({ planned, listing }) {
  const directory = mkdtempSync(path.join(tmpdir(), 'e2e-shard-plan-'));
  const plan = path.join(directory, 'shard-1.list');
  const listed = path.join(directory, 'listing.txt');
  writeFileSync(plan, `${planned.join('\n')}\n`);
  writeFileSync(listed, listing);
  const result = spawnSync(process.execPath, [script, 'check', '--plan', plan, '--listing', listed], {
    encoding: 'utf8',
  });
  assert.doesNotMatch(result.stderr, /Cannot find module/);
  return result;
}

test('The_check_subcommand_exits_0_on_the_good_case', () => {
  assert.equal(runCheck({ planned: PLANNED, listing: listingOf(GOOD) }).status, 0);
});

test('The_check_subcommand_exits_1_and_names_a_missing_entry_on_stderr', () => {
  const result = runCheck({ planned: PLANNED, listing: listingOf(GOOD.filter((entry) => entry.file !== 'b.spec.ts')) });
  assert.equal(result.status, 1);
  assert.match(result.stderr, /\[chromium\] › b\.spec\.ts/);
});

// ---- verify ------------------------------------------------------------

const FULL = [
  SEED_FILE,
  { project: 'kiosk', file: 'kiosk-a.spec.ts', tests: 2 },
  { project: 'chromium', file: 'b.spec.ts' },
  { project: 'chromium', file: 'c.spec.ts' },
  CLEANUP_FILE,
];
const shardOf = (entries, files) => ({ entries, listing: listingOf(files) });
const GOOD_SHARDS = [
  shardOf([key('kiosk', 'kiosk-a.spec.ts')], [SEED_FILE, FULL[1], CLEANUP_FILE]),
  shardOf([key('chromium', 'b.spec.ts'), key('chromium', 'c.spec.ts')], [FULL[2], FULL[3], CLEANUP_FILE]),
];

test('Verify_passes_a_partition_where_every_shard_is_smaller_and_every_listing_matches', async () => {
  const { verifyPlan } = await load();
  assert.deepEqual(verifyPlan({ full: listingOf(FULL), shards: GOOD_SHARDS }), { ok: true, problems: [] });
});

test('Verify_reports_a_gap_when_a_primary_file_is_in_no_shard', async () => {
  const { verifyPlan } = await load();
  const shards = [GOOD_SHARDS[0], shardOf([key('chromium', 'b.spec.ts')], [FULL[2], CLEANUP_FILE])];

  const result = verifyPlan({ full: listingOf(FULL), shards });

  assert.equal(result.ok, false);
  assert.ok(
    result.problems.some((problem) => /gap/i.test(problem) && problem.includes('[chromium] › c.spec.ts')),
    result.problems.join('\n'),
  );
});

test('Verify_reports_an_overlap_when_a_primary_file_is_in_two_shards', async () => {
  const { verifyPlan } = await load();
  const shards = [
    GOOD_SHARDS[0],
    shardOf(
      [key('chromium', 'b.spec.ts'), key('chromium', 'c.spec.ts'), key('kiosk', 'kiosk-a.spec.ts')],
      [FULL[1], FULL[2], FULL[3], SEED_FILE, CLEANUP_FILE],
    ),
  ];

  const result = verifyPlan({ full: listingOf(FULL), shards });

  assert.equal(result.ok, false);
  assert.ok(
    result.problems.some((problem) => /overlap/i.test(problem) && problem.includes('[kiosk] › kiosk-a.spec.ts')),
    result.problems.join('\n'),
  );
});

test('Verify_reports_a_shard_that_is_not_smaller_than_the_full_set', async () => {
  const { verifyPlan } = await load();
  const everything = shardOf(
    FULL.filter((entry) => entry !== SEED_FILE && entry !== CLEANUP_FILE).map((entry) =>
      key(entry.project, entry.file),
    ),
    FULL,
  );

  const result = verifyPlan({ full: listingOf(FULL), shards: [everything] });

  assert.equal(result.ok, false);
  assert.ok(
    result.problems.some((problem) => /not smaller/i.test(problem)),
    result.problems.join('\n'),
  );
});

test('Verify_reports_a_shard_whose_listing_differs_from_its_plan', async () => {
  const { verifyPlan } = await load();
  const shards = [
    GOOD_SHARDS[0],
    shardOf([key('chromium', 'b.spec.ts'), key('chromium', 'c.spec.ts')], [FULL[2], CLEANUP_FILE]),
  ];

  const result = verifyPlan({ full: listingOf(FULL), shards });

  assert.equal(result.ok, false);
  assert.ok(
    result.problems.some((problem) => /missing/i.test(problem) && problem.includes('[chromium] › c.spec.ts')),
    result.problems.join('\n'),
  );
});
