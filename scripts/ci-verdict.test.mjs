// Spec 506 T006 (SC-012): the outcome table of the verdict.
//
//   decide({ bucket, needs }) -> { red, mode, notSelected, failures }
//     bucket   'backend' expects only `backend`; 'full' expects every job
//     needs    toJSON(needs): { <job>: { result } }
//     mode     'full' for bucket full, otherwise 'selective'
//     notSelected  [{ job, reason }] in the canonical order below
//     failures     [{ job, reason }]; reason is 'selection not computed',
//                  'no verdict: cancelled', 'skipped', or 'failure'
//   renderSummary(decision) -> Markdown
//   The CLI reads NEEDS_JSON and BUCKET, appends the summary to
//   GITHUB_STEP_SUMMARY, prints the notice on stdout, and exits 1 when red.

import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { mkdtempSync, readFileSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { fileURLToPath } from 'node:url';
import path from 'node:path';
import test from 'node:test';

const script = path.join(path.dirname(fileURLToPath(import.meta.url)), 'ci-verdict.mjs');

const JOBS = [
  'backend',
  'frontend',
  'integration-shards',
  'integration-shard-coverage',
  'e2e-shards',
  'e2e-shard-coverage',
];
const RESULTS = ['success', 'failure', 'cancelled', 'skipped'];

async function decide(input) {
  const module = await import('./ci-verdict.mjs');
  return module.decide(input);
}

async function renderSummary(decision) {
  const module = await import('./ci-verdict.mjs');
  return module.renderSummary(decision);
}

function needsOf(results, changes = 'success') {
  const needs = { changes: { result: changes, outputs: {} } };
  for (const job of JOBS) {
    needs[job] = { result: results[job] ?? 'skipped', outputs: {} };
  }
  return needs;
}

function allSuccess() {
  return Object.fromEntries(JOBS.map((job) => [job, 'success']));
}

function onlyBackend(backend = 'success') {
  return { backend };
}

function runCli({ needs, bucket }) {
  const directory = mkdtempSync(path.join(tmpdir(), 'ci-verdict-'));
  const summaryPath = path.join(directory, 'summary.md');
  writeFileSync(summaryPath, '');
  const env = { PATH: process.env.PATH, GITHUB_STEP_SUMMARY: summaryPath };
  if (needs !== undefined) env.NEEDS_JSON = typeof needs === 'string' ? needs : JSON.stringify(needs);
  if (bucket !== undefined) env.BUCKET = bucket;
  const result = spawnSync(process.execPath, [script], { env, encoding: 'utf8' });
  assert.doesNotMatch(result.stderr, /Cannot find module/, 'the script must exist: a crash is not a verdict');
  return {
    status: result.status,
    stdout: result.stdout,
    stderr: result.stderr,
    summary: readFileSync(summaryPath, 'utf8'),
  };
}

// Independent oracle for one job under test, others held at their default.
function expectedRed(result, expected) {
  if (expected) return result !== 'success';
  return result === 'failure' || result === 'cancelled';
}

for (const job of JOBS) {
  for (const result of RESULTS) {
    test(`Full_bucket_with_${job.replaceAll('-', '_')}_${result}_is_${expectedRed(result, true) ? 'red' : 'green'}`, async () => {
      const decision = await decide({ bucket: 'full', needs: needsOf({ ...allSuccess(), [job]: result }) });
      assert.equal(decision.red, expectedRed(result, true));
    });

    if (job === 'backend') continue;

    test(`Backend_bucket_with_${job.replaceAll('-', '_')}_${result}_and_not_expected_is_${expectedRed(result, false) ? 'red' : 'green'}`, async () => {
      const decision = await decide({ bucket: 'backend', needs: needsOf({ ...onlyBackend(), [job]: result }) });
      assert.equal(decision.red, expectedRed(result, false));
    });
  }
}

for (const changes of ['failure', 'cancelled', 'skipped']) {
  test(`A_changes_job_that_is_${changes}_is_red_with_selection_not_computed`, async () => {
    const decision = await decide({
      bucket: 'full',
      needs: needsOf(Object.fromEntries(JOBS.map((job) => [job, 'skipped'])), changes),
    });
    assert.equal(decision.red, true);
    assert.ok(
      decision.failures.some((failure) => failure.job === 'changes' && failure.reason === 'selection not computed'),
    );
  });
}

test('Backend_bucket_expects_only_backend_so_the_other_five_skipped_are_green', async () => {
  const decision = await decide({ bucket: 'backend', needs: needsOf(onlyBackend()) });
  assert.equal(decision.red, false);
  assert.equal(decision.mode, 'selective');
  assert.deepEqual(
    decision.notSelected.map((entry) => entry.job),
    JOBS.filter((job) => job !== 'backend'),
  );
});

test('Full_bucket_expects_everything_and_names_no_job_as_not_selected', async () => {
  const decision = await decide({ bucket: 'full', needs: needsOf(allSuccess()) });
  assert.equal(decision.red, false);
  assert.equal(decision.mode, 'full');
  assert.deepEqual(decision.notSelected, []);
});

test('A_backend_bucket_where_backend_itself_is_skipped_is_red', async () => {
  const decision = await decide({ bucket: 'backend', needs: needsOf({}) });
  assert.equal(decision.red, true);
});

test('A_job_that_was_not_expected_but_failed_is_red_and_named', async () => {
  const decision = await decide({ bucket: 'backend', needs: needsOf({ backend: 'success', 'e2e-shards': 'failure' }) });
  assert.equal(decision.red, true);
  assert.ok(decision.failures.some((failure) => failure.job === 'e2e-shards'));
});

test('A_cancelled_expected_job_reads_no_verdict_cancelled', async () => {
  const decision = await decide({ bucket: 'full', needs: needsOf({ ...allSuccess(), frontend: 'cancelled' }) });
  assert.deepEqual(decision.failures, [{ job: 'frontend', reason: 'no verdict: cancelled' }]);
});

test('The_summary_says_not_selected_bucket_backend_for_each_unselected_job', async () => {
  const decision = await decide({ bucket: 'backend', needs: needsOf(onlyBackend()) });
  const summary = await renderSummary(decision);
  for (const job of JOBS.filter((name) => name !== 'backend')) {
    assert.match(summary, new RegExp(`${job}.*not selected: bucket backend`));
  }
});

test('The_summary_reads_no_verdict_cancelled_and_names_every_failing_job', async () => {
  const decision = await decide({
    bucket: 'full',
    needs: needsOf({ ...allSuccess(), frontend: 'cancelled', 'e2e-shards': 'failure' }),
  });
  const summary = await renderSummary(decision);
  assert.match(summary, /frontend.*no verdict: cancelled/);
  assert.match(summary, /e2e-shards/);
});

test('The_summary_says_selection_not_computed_when_changes_did_not_succeed', async () => {
  const decision = await decide({ bucket: 'full', needs: needsOf({}, 'failure') });
  assert.match(await renderSummary(decision), /selection not computed/);
});

test('The_cli_exits_0_and_prints_the_notice_for_a_green_backend_bucket', () => {
  const { status, stdout, summary } = runCli({ needs: needsOf(onlyBackend()), bucket: 'backend' });
  assert.equal(status, 0);
  assert.ok(
    stdout
      .split('\n')
      .includes(
        '::notice title=verdict::mode=selective not-selected=frontend,integration-shards,integration-shard-coverage,e2e-shards,e2e-shard-coverage',
      ),
    stdout,
  );
  assert.match(summary, /not selected: bucket backend/);
});

test('The_cli_prints_not_selected_none_for_a_green_full_run', () => {
  const { status, stdout } = runCli({ needs: needsOf(allSuccess()), bucket: 'full' });
  assert.equal(status, 0);
  assert.ok(stdout.split('\n').includes('::notice title=verdict::mode=full not-selected=none'), stdout);
});

test('The_cli_exits_1_and_names_the_failing_job_for_a_red_run', () => {
  const { status, summary } = runCli({ needs: needsOf({ ...allSuccess(), 'e2e-shards': 'failure' }), bucket: 'full' });
  assert.equal(status, 1);
  assert.match(summary, /e2e-shards/);
});

test('The_cli_exits_1_for_a_cancelled_run', () => {
  const { status, summary } = runCli({ needs: needsOf(allSuccess(), 'cancelled'), bucket: 'full' });
  assert.equal(status, 1);
  assert.match(summary, /selection not computed/);
});

test('The_cli_exits_1_when_NEEDS_JSON_is_missing_or_unparseable', () => {
  for (const input of [{ bucket: 'full' }, { needs: '{not json', bucket: 'full' }]) {
    const { status, summary } = runCli(input);
    assert.equal(status, 1);
    assert.match(summary, /selection not computed/);
  }
});

test('The_cli_exits_1_for_an_unknown_bucket_because_a_selection_it_cannot_read_is_not_a_verdict', () => {
  assert.equal(runCli({ needs: needsOf(allSuccess()), bucket: 'nonsense' }).status, 1);
  assert.equal(runCli({ needs: needsOf(allSuccess()) }).status, 1);
});
