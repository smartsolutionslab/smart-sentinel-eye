// Spec 506 T008: `buildDurations({ reports, run, date })` folds the four
// `test-results/e2e-report.json` files (Playwright JSON reports) into the
// checked-in durations data; `serialiseDurations(data)` writes it.

import assert from 'node:assert/strict';
import test from 'node:test';

async function load() {
  return import('./e2e-durations-refresh.mjs');
}

// A Playwright JSON report: suites -> specs -> tests[{ projectName, results[{ duration (ms) }] }].
function report(tests) {
  const byFile = new Map();
  for (const { project, file, attempts } of tests) {
    const specs = byFile.get(file) ?? [];
    specs.push({
      title: 'a test',
      file,
      tests: [{ projectName: project, results: attempts.map((duration) => ({ duration })) }],
    });
    byFile.set(file, specs);
  }
  return { suites: [...byFile].map(([file, specs]) => ({ title: file, file, specs })) };
}

test('Attempts_are_summed_per_project_and_file_across_four_reports', async () => {
  const { buildDurations } = await load();
  const reports = [
    report([
      { project: 'chromium', file: 'cameras.spec.ts', attempts: [2000, 3000] },
      { project: 'chromium', file: 'cameras.spec.ts', attempts: [1000] },
    ]),
    report([{ project: 'kiosk', file: 'kiosk-identity.spec.ts', attempts: [10000] }]),
    report([{ project: 'chromium', file: 'layouts.spec.ts', attempts: [4000, 4000, 4000] }]),
    report([{ project: 'chromium', file: 'audit.spec.ts', attempts: [5000] }]),
  ];

  const data = buildDurations({ reports, run: '43754486129', date: '2026-12-10' });

  assert.deepEqual(data.files, {
    'chromium › audit.spec.ts': 5,
    'chromium › cameras.spec.ts': 6,
    'chromium › layouts.spec.ts': 12,
    'kiosk › kiosk-identity.spec.ts': 10,
  });
});

test('The_same_file_in_two_projects_is_two_keys', async () => {
  const { buildDurations } = await load();
  const reports = [
    report([
      { project: 'kiosk', file: 'shared.spec.ts', attempts: [1000] },
      { project: 'wall', file: 'shared.spec.ts', attempts: [2000] },
    ]),
  ];

  const data = buildDurations({ reports, run: '1', date: '2026-12-10' });

  assert.deepEqual(data.files, { 'kiosk › shared.spec.ts': 1, 'wall › shared.spec.ts': 2 });
});

test('Seed_and_cleanup_are_recorded_as_dependencies_and_not_as_files', async () => {
  const { buildDurations } = await load();
  const dependencyTests = [
    { project: 'seed', file: 'auth.setup.ts', attempts: [4000] },
    { project: 'cleanup', file: 'archive.teardown.ts', attempts: [2000] },
  ];
  const reports = [
    report([...dependencyTests, { project: 'chromium', file: 'a.spec.ts', attempts: [1000] }]),
    report([...dependencyTests, { project: 'kiosk', file: 'kiosk-b.spec.ts', attempts: [1000] }]),
    report([
      { project: 'cleanup', file: 'archive.teardown.ts', attempts: [2000] },
      { project: 'chromium', file: 'c.spec.ts', attempts: [1000] },
    ]),
    report([
      { project: 'cleanup', file: 'archive.teardown.ts', attempts: [2000] },
      { project: 'chromium', file: 'd.spec.ts', attempts: [1000] },
    ]),
  ];

  const data = buildDurations({ reports, run: '1', date: '2026-12-10' });

  assert.deepEqual(data.dependencies, { cleanup: 2, seed: 4 });
  assert.ok(Object.keys(data.files).every((name) => !name.startsWith('seed ') && !name.startsWith('cleanup ')));
});

test('The_source_records_the_run_and_the_date', async () => {
  const { buildDurations } = await load();

  const data = buildDurations({ reports: [report([])], run: '43754486129', date: '2026-12-10' });

  assert.deepEqual(data.source, { run: '43754486129', date: '2026-12-10' });
});

test('The_output_has_sorted_keys_two_space_indent_and_a_trailing_newline', async () => {
  const { buildDurations, serialiseDurations } = await load();
  const reports = [
    report([
      { project: 'kiosk', file: 'z.spec.ts', attempts: [1000] },
      { project: 'chromium', file: 'a.spec.ts', attempts: [1000] },
      { project: 'chromium', file: 'm.spec.ts', attempts: [1000] },
    ]),
  ];

  const text = serialiseDurations(buildDurations({ reports, run: '1', date: '2026-12-10' }));
  const parsed = JSON.parse(text);

  assert.ok(text.endsWith('}\n'));
  assert.ok(!text.endsWith('\n\n'));
  assert.deepEqual(Object.keys(parsed), [...Object.keys(parsed)].sort());
  assert.deepEqual(Object.keys(parsed.files), [...Object.keys(parsed.files)].sort());
  assert.equal(text, `${JSON.stringify(parsed, null, 2)}\n`);
  assert.match(text, /\n {2}"files": \{\n {4}"chromium › a\.spec\.ts": 1,/);
});
