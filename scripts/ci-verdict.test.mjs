// The outcome table of the verdict (ADR-0194 §6).
//
//   decide({ needs, failedJobs }) -> { red, mode, notSelected, failures }
//     needs        toJSON(needs): { <job>: { result } }, and needs.changes.outputs is the selection:
//                  mode, frontend, e2e, integration, integration_partition_guard (strings)
//     mode         'full' or 'selective', as the selection says
//     notSelected  [{ job, reason }] in the canonical order below
//     failures     [{ job, reason }]; reason is 'selection not computed',
//                  'no verdict: cancelled', 'skipped', or 'failure'
//   renderSummary(decision) -> Markdown
//   The CLI reads NEEDS_JSON and FAILED_JOBS, appends the summary to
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

const selectionOf = (mode, frontend, e2e, integration, guard) => ({ mode, frontend, e2e, integration, integration_partition_guard: guard });
const FULL = selectionOf('full', 'all', 'true', 'all', 'true');
const GUARDS_ONLY = selectionOf('selective', 'none', 'false', 'none', 'false');
const ONE_CONTEXT = selectionOf('selective', 'none', 'true', 'contexts', 'false');

// Which jobs each selection expects, written out rather than computed.
const SELECTIONS = {
  Full_run: [FULL, JOBS],
  Guards_only_run: [GUARDS_ONLY, ['backend']],
  One_context_run: [ONE_CONTEXT, ['backend', 'integration-shards', 'e2e-shards', 'e2e-shard-coverage']],
  Integration_test_change_run: [selectionOf('selective', 'none', 'false', 'all', 'true'), ['backend', 'integration-shards', 'integration-shard-coverage']],
  One_app_run: [selectionOf('selective', 'selected', 'true', 'none', 'false'), ['backend', 'frontend', 'e2e-shards', 'e2e-shard-coverage']],
  Every_app_run: [selectionOf('selective', 'all', 'true', 'none', 'false'), ['backend', 'frontend', 'e2e-shards', 'e2e-shard-coverage']],
  Domain_only_run: [selectionOf('selective', 'none', 'false', 'contexts', 'false'), ['backend', 'integration-shards']],
};

function needsOf(results, { selection = FULL, changes = 'success' } = {}) {
  const needs = { changes: { result: changes, outputs: selection } };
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

const succeeded = (jobs) => Object.fromEntries(jobs.map((job) => [job, 'success']));
const guardsOnly = (results) => needsOf(results, { selection: GUARDS_ONLY });

function runCli({ needs, failedJobs }) {
  const directory = mkdtempSync(path.join(tmpdir(), 'ci-verdict-'));
  const summaryPath = path.join(directory, 'summary.md');
  writeFileSync(summaryPath, '');
  const env = { PATH: process.env.PATH, GITHUB_STEP_SUMMARY: summaryPath };
  if (needs !== undefined) env.NEEDS_JSON = typeof needs === 'string' ? needs : JSON.stringify(needs);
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

for (const [name, [selection, expected]] of Object.entries(SELECTIONS)) {
  for (const job of JOBS) {
    for (const result of RESULTS) {
      const red = expectedRed(result, expected.includes(job));
      test(`${name}_with_${job.replaceAll('-', '_')}_${result}_is_${red ? 'red' : 'green'}`, async () => {
        const decision = await decide({ needs: needsOf({ ...succeeded(expected), [job]: result }, { selection }) });
        assert.equal(decision.red, red);
      });
    }
  }
}

test('A_full_run_expects_every_job_whatever_the_other_outputs_say', async () => {
  const selection = selectionOf('full', 'none', 'false', 'none', 'false');
  const decision = await decide({ needs: needsOf(onlyBackend(), { selection }) });
  assert.equal(decision.red, true);
  assert.deepEqual(decision.notSelected, []);
});

for (const [name, selection] of [
  ['no_outputs', {}],
  ['an_unknown_mode', { ...GUARDS_ONLY, mode: 'shadow' }],
  ['no_frontend_scope', { ...GUARDS_ONLY, frontend: undefined }],
  ['an_unknown_frontend_scope', { ...GUARDS_ONLY, frontend: 'some' }],
  ['no_e2e', { ...GUARDS_ONLY, e2e: undefined }],
  ['an_empty_e2e', { ...GUARDS_ONLY, e2e: '' }],
  ['an_unknown_integration_scope', { ...GUARDS_ONLY, integration: 'some' }],
  ['no_partition_guard', { ...GUARDS_ONLY, integration_partition_guard: undefined }],
]) {
  test(`A_selection_with_${name}_is_red_because_it_cannot_be_read`, async () => {
    const decision = await decide({ needs: needsOf(allSuccess(), { selection }) });
    assert.equal(decision.red, true);
    assert.deepEqual(decision.failures, [{ job: 'changes', reason: 'selection not computed' }]);
  });
}

for (const changes of ['failure', 'cancelled', 'skipped']) {
  test(`A_changes_job_that_is_${changes}_is_red_with_selection_not_computed`, async () => {
    const decision = await decide({ needs: needsOf({}, { changes }) });
    assert.equal(decision.red, true);
    assert.ok(
      decision.failures.some((failure) => failure.job === 'changes' && failure.reason === 'selection not computed'),
    );
  });
}

test('A_guards_only_run_expects_only_backend_so_the_other_five_skipped_are_green', async () => {
  const decision = await decide({ needs: guardsOnly(onlyBackend()) });
  assert.equal(decision.red, false);
  assert.equal(decision.mode, 'selective');
  assert.deepEqual(
    decision.notSelected.map((entry) => entry.job),
    JOBS.filter((job) => job !== 'backend'),
  );
});

test('A_full_run_names_no_job_as_not_selected', async () => {
  const decision = await decide({ needs: needsOf(allSuccess()) });
  assert.equal(decision.red, false);
  assert.equal(decision.mode, 'full');
  assert.deepEqual(decision.notSelected, []);
});

test('A_selective_run_where_backend_itself_is_skipped_is_red', async () => {
  const decision = await decide({ needs: guardsOnly({}) });
  assert.equal(decision.red, true);
});

test('A_job_that_was_not_expected_but_failed_is_red_and_named', async () => {
  const decision = await decide({ needs: guardsOnly({ backend: 'success', 'e2e-shards': 'failure' }) });
  assert.equal(decision.red, true);
  assert.ok(decision.failures.some((failure) => failure.job === 'e2e-shards'));
});

test('A_selected_job_that_was_skipped_is_red_and_reads_skipped', async () => {
  const needs = needsOf(succeeded(['backend', 'e2e-shards', 'e2e-shard-coverage']), { selection: ONE_CONTEXT });
  const decision = await decide({ needs });
  assert.deepEqual(decision.failures, [{ job: 'integration-shards', reason: 'skipped' }]);
});

test('A_cancelled_expected_job_reads_no_verdict_cancelled', async () => {
  const decision = await decide({ needs: needsOf({ ...allSuccess(), frontend: 'cancelled' }) });
  assert.deepEqual(decision.failures, [{ job: 'frontend', reason: 'no verdict: cancelled' }]);
});

test('The_summary_says_why_each_unselected_job_was_not_selected', async () => {
  const summary = await renderSummary(await decide({ needs: guardsOnly(onlyBackend()) }));
  for (const job of JOBS.filter((name) => name !== 'backend')) {
    assert.match(summary, new RegExp(`^- ${job}: not selected: \\S.*$`, 'm'));
  }
});

test('The_summary_reads_no_verdict_cancelled_and_names_every_failing_job', async () => {
  const decision = await decide({ needs: needsOf({ ...allSuccess(), frontend: 'cancelled', 'e2e-shards': 'failure' }) });
  const summary = await renderSummary(decision);
  assert.match(summary, /frontend.*no verdict: cancelled/);
  assert.match(summary, /e2e-shards/);
});

test('The_summary_says_selection_not_computed_when_changes_did_not_succeed', async () => {
  const decision = await decide({ needs: needsOf({}, { changes: 'failure' }) });
  assert.match(await renderSummary(decision), /selection not computed/);
});

test('The_cli_exits_0_and_prints_the_notice_for_a_green_guards_only_run', () => {
  const { status, stdout, summary } = runCli({ needs: guardsOnly(onlyBackend()) });
  assert.equal(status, 0);
  assert.ok(
    stdout
      .split('\n')
      .includes(
        '::notice title=verdict::mode=selective not-selected=frontend,integration-shards,integration-shard-coverage,e2e-shards,e2e-shard-coverage',
      ),
    stdout,
  );
  assert.match(summary, /not selected: /);
});

test('The_cli_prints_not_selected_none_for_a_green_full_run', () => {
  const { status, stdout } = runCli({ needs: needsOf(allSuccess()) });
  assert.equal(status, 0);
  assert.ok(stdout.split('\n').includes('::notice title=verdict::mode=full not-selected=none'), stdout);
});

test('The_cli_exits_1_and_names_the_failing_job_for_a_red_run', () => {
  const { status, summary } = runCli({ needs: needsOf({ ...allSuccess(), 'e2e-shards': 'failure' }) });
  assert.equal(status, 1);
  assert.match(summary, /e2e-shards/);
});

test('The_cli_exits_1_for_a_cancelled_run', () => {
  const { status, summary } = runCli({ needs: needsOf(allSuccess(), { changes: 'cancelled' }) });
  assert.equal(status, 1);
  assert.match(summary, /selection not computed/);
});

test('The_cli_exits_1_when_NEEDS_JSON_is_missing_or_unparseable', () => {
  for (const input of [{}, { needs: '{not json' }]) {
    const { status, summary } = runCli(input);
    assert.equal(status, 1);
    assert.match(summary, /selection not computed/);
  }
});

// Spec 506 phase 6, IR-2: the verdict reads every need it is given, not a hard-coded list.
// A job added to ci.yml and to `verdict.needs` but not to this script must still gate the run.

for (const [name, selection, results] of [
  ['Full_run', FULL, allSuccess()],
  ['Selective_run', GUARDS_ONLY, onlyBackend()],
]) {
  for (const result of ['failure', 'cancelled', 'skipped']) {
    if (name === 'Selective_run' && result === 'skipped') continue;
    test(`${name}_with_an_unknown_need_that_is_${result}_is_red`, async () => {
      const needs = { ...needsOf(results, { selection }), 'a-job-added-later': { result, outputs: {} } };
      const decision = await decide({ needs });
      assert.equal(decision.red, true);
      assert.ok(decision.failures.some((failure) => failure.job === 'a-job-added-later'));
    });
  }
}

test('An_unknown_need_that_succeeded_does_not_turn_the_verdict_red', async () => {
  const needs = { ...needsOf(allSuccess()), 'a-job-added-later': { result: 'success', outputs: {} } };
  const decision = await decide({ needs });
  assert.equal(decision.red, false);
});

// Spec 506 phase 6, IR-3 / CR-1. A job that fails a step and then cancels the run reports
// `cancelled`, so the verdict is told which jobs had a failed step.
//
//   decide({ needs, failedJobs })
//     failedJobs  array of job keys that had a failed step (default []); the CLI reads it
//                 from FAILED_JOBS, a comma-separated list ('' or unset is none)
//   a failed job reads reason 'failure', whatever its result; it is listed before the others
//   any other job that is cancelled reads `cancelled after <failedJobs joined by ', '> failed`
//   without failedJobs a cancelled job still reads 'no verdict: cancelled'

function selfCancelledRun(failedJobs, selection = FULL) {
  const cancelled = Object.fromEntries(JOBS.map((job) => [job, 'cancelled']));
  return { needs: needsOf(selection === FULL ? cancelled : { backend: 'cancelled' }, { selection }), failedJobs };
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

test('A_failed_job_in_a_guards_only_run_is_named_as_a_failure', async () => {
  const decision = await decide(selfCancelledRun(['backend'], GUARDS_ONLY));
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
