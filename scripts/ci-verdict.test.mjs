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

function runCli({ needs, bucket, shadow, failedJobs }) {
  const directory = mkdtempSync(path.join(tmpdir(), 'ci-verdict-'));
  const summaryPath = path.join(directory, 'summary.md');
  writeFileSync(summaryPath, '');
  const env = { PATH: process.env.PATH, GITHUB_STEP_SUMMARY: summaryPath };
  if (needs !== undefined) env.NEEDS_JSON = typeof needs === 'string' ? needs : JSON.stringify(needs);
  if (bucket !== undefined) env.BUCKET = bucket;
  if (shadow !== undefined) env.SHADOW_JSON = typeof shadow === 'string' ? shadow : JSON.stringify(shadow);
  if (failedJobs !== undefined) env.FAILED_JOBS = failedJobs;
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

// Spec 506 phase 6, IR-2: the verdict reads every need it is given, not a hard-coded list.
// A job added to ci.yml and to `verdict.needs` but not to this script must still gate the run.

for (const [bucket, result] of [
  ['full', 'failure'],
  ['full', 'cancelled'],
  ['full', 'skipped'],
  ['backend', 'failure'],
  ['backend', 'cancelled'],
]) {
  test(`${bucket[0].toUpperCase()}${bucket.slice(1)}_bucket_with_an_unknown_need_that_is_${result}_is_red`, async () => {
    const results = bucket === 'full' ? allSuccess() : onlyBackend();
    const needs = { ...needsOf(results), 'a-job-added-later': { result, outputs: {} } };
    const decision = await decide({ bucket, needs });
    assert.equal(decision.red, true);
    assert.ok(decision.failures.some((failure) => failure.job === 'a-job-added-later'));
  });
}

test('An_unknown_need_that_succeeded_does_not_turn_the_verdict_red', async () => {
  const needs = { ...needsOf(allSuccess()), 'a-job-added-later': { result: 'success', outputs: {} } };
  const decision = await decide({ bucket: 'full', needs });
  assert.equal(decision.red, false);
});

// Spec 506 phase 6, IR-3 / CR-1. A job that fails a step and then cancels the run reports
// `cancelled`, so the verdict is told which jobs had a failed step.
//
//   decide({ bucket, needs, failedJobs })
//     failedJobs  array of job keys that had a failed step (default []); the CLI reads it
//                 from FAILED_JOBS, a comma-separated list ('' or unset is none)
//   a failed job reads reason 'failure', whatever its result; it is listed before the others
//   any other job that is cancelled reads `cancelled after <failedJobs joined by ', '> failed`
//   without failedJobs a cancelled job still reads 'no verdict: cancelled'

function selfCancelledRun(failedJobs, bucket = 'full') {
  const cancelled = Object.fromEntries(JOBS.map((job) => [job, 'cancelled']));
  return { bucket, needs: needsOf(bucket === 'full' ? cancelled : { backend: 'cancelled' }), failedJobs };
}

test('A_job_that_failed_a_step_and_cancelled_the_run_is_named_as_a_failure', async () => {
  const decision = await decide(selfCancelledRun(['integration-shards']));
  assert.equal(decision.red, true);
  assert.deepEqual(decision.failures[0], { job: 'integration-shards', reason: 'failure' });
});

test('Jobs_cancelled_as_a_consequence_say_which_job_failed', async () => {
  const decision = await decide(selfCancelledRun(['integration-shards']));
  const frontend = decision.failures.find((failure) => failure.job === 'frontend');
  assert.equal(frontend?.reason, 'cancelled after integration-shards failed');
});

test('Two_failed_jobs_are_both_named_as_failures_and_both_named_in_the_consequence', async () => {
  const decision = await decide(selfCancelledRun(['backend', 'frontend']));
  assert.deepEqual(
    decision.failures.slice(0, 2),
    [
      { job: 'backend', reason: 'failure' },
      { job: 'frontend', reason: 'failure' },
    ],
  );
  const shards = decision.failures.find((failure) => failure.job === 'e2e-shards');
  assert.equal(shards?.reason, 'cancelled after backend, frontend failed');
});

test('A_failed_job_in_the_backend_bucket_is_named_as_a_failure', async () => {
  const decision = await decide(selfCancelledRun(['backend'], 'backend'));
  assert.deepEqual(decision.failures, [{ job: 'backend', reason: 'failure' }]);
});

test('The_summary_of_a_self_cancelled_run_never_says_no_verdict_for_the_failed_job', async () => {
  const summary = await renderSummary(await decide(selfCancelledRun(['e2e-shards'])));
  assert.match(summary, /^- e2e-shards: failure$/m);
  assert.match(summary, /^- backend: cancelled after e2e-shards failed$/m);
  assert.doesNotMatch(summary, /no verdict/);
});

test('A_cancelled_job_with_no_failed_job_still_reads_no_verdict', async () => {
  const decision = await decide({ ...selfCancelledRun([]), failedJobs: [] });
  assert.ok(decision.failures.every((failure) => failure.reason === 'no verdict: cancelled'));
});

test('The_cli_reads_the_failed_jobs_from_FAILED_JOBS', () => {
  const directory = mkdtempSync(path.join(tmpdir(), 'ci-verdict-failed-'));
  const summaryPath = path.join(directory, 'summary.md');
  writeFileSync(summaryPath, '');
  const cancelled = Object.fromEntries(JOBS.map((job) => [job, 'cancelled']));
  const result = spawnSync(process.execPath, [script], {
    env: {
      PATH: process.env.PATH,
      GITHUB_STEP_SUMMARY: summaryPath,
      BUCKET: 'full',
      NEEDS_JSON: JSON.stringify(needsOf(cancelled)),
      FAILED_JOBS: 'frontend',
    },
    encoding: 'utf8',
  });
  const summary = readFileSync(summaryPath, 'utf8');
  assert.equal(result.status, 1);
  assert.match(summary, /^- frontend: failure$/m);
  assert.doesNotMatch(summary, /^- frontend: .*no verdict/m);
});

// ---- the would-be verdict of the selector in shadow ----

const wouldSelect = (...jobs) => ({ mode: 'selective', reason: '1 changed path', jobs });

test('A_failure_outside_the_would_be_selection_is_named_as_missed', () => {
  const needs = needsOf({ ...allSuccess(), 'e2e-shards': 'failure' });
  const { status, summary } = runCli({ needs, bucket: 'full', shadow: wouldSelect('backend') });
  assert.equal(status, 1);
  assert.match(summary, /^- shadow: selective \(1 changed path\), would run backend$/m);
  assert.match(summary, /^- shadow: would have missed e2e-shards$/m);
});

test('A_failure_inside_the_would_be_selection_would_be_red_too', () => {
  const needs = needsOf({ ...allSuccess(), backend: 'failure' });
  const { summary } = runCli({ needs, bucket: 'full', shadow: wouldSelect('backend') });
  assert.match(summary, /^- shadow: would be red$/m);
  assert.doesNotMatch(summary, /would have missed/);
});

test('A_green_run_would_be_green_and_misses_nothing', () => {
  const { status, summary } = runCli({ needs: needsOf(allSuccess()), bucket: 'full', shadow: wouldSelect('backend') });
  assert.equal(status, 0);
  assert.match(summary, /^- shadow: would be green$/m);
  assert.doesNotMatch(summary, /would have missed/);
});

test('A_job_cancelled_because_another_failed_is_not_a_miss_and_leaves_the_would_be_verdict_open', () => {
  const needs = needsOf({ ...allSuccess(), backend: 'cancelled', 'e2e-shards': 'cancelled', 'integration-shards': 'cancelled' });
  const { summary } = runCli({ needs, bucket: 'full', shadow: wouldSelect('backend'), failedJobs: 'e2e-shards' });
  assert.match(summary, /^- shadow: would have missed e2e-shards$/m);
  assert.match(summary, /^- shadow: no would-be verdict, backend did not finish$/m);
});

test('A_failure_in_a_partly_selected_job_has_to_be_looked_at_by_hand', () => {
  const needs = needsOf({ ...allSuccess(), 'integration-shards': 'failure' });
  const shadow = { ...wouldSelect('backend', 'integration-shards'), partial: { 'integration-shards': 'Automation ServiceDefaults' } };
  const { summary } = runCli({ needs, bucket: 'full', shadow });
  assert.match(summary, /^- shadow: integration-shards would run only Automation ServiceDefaults: check by hand whether the failure lies in it$/m);
  assert.doesNotMatch(summary, /would be/);
});

test('A_job_the_selector_wanted_and_the_classifier_left_out_leaves_the_would_be_verdict_open', () => {
  const { summary } = runCli({ needs: needsOf(onlyBackend()), bucket: 'backend', shadow: wouldSelect('backend', 'frontend') });
  assert.match(summary, /^- shadow: no would-be verdict, frontend did not finish$/m);
});

for (const [name, shadow] of [['missing', undefined], ['empty', ''], ['unreadable', '{'], ['of_another_shape', '{"mode":"selective"}']]) {
  test(`A_shadow_selection_that_is_${name}_changes_nothing`, () => {
    const { status, summary } = runCli({ needs: needsOf(allSuccess()), bucket: 'full', shadow });
    assert.equal(status, 0);
    assert.doesNotMatch(summary, /shadow/);
  });
}
