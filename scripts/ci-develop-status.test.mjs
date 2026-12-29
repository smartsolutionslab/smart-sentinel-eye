// The JSON files in fixtures/ci-develop-status are answers `gh` gave for this repository, with the job
// fields reduced to name, status and conclusion.

import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { chmodSync, mkdtempSync, readFileSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const script = path.join(here, 'ci-develop-status.mjs');
const recorded = (name) => readFileSync(path.join(here, 'fixtures', 'ci-develop-status', `${name}.json`), 'utf8');

const runs = JSON.parse(recorded('runs-red-develop'));
const failedJobs = recorded('jobs-failed-attempt-1');
const redIndex = runs.findIndex((run) => run.conclusion === 'failure');
const redRun = runs[redIndex];
const baseline = runs.slice(redIndex).find((run) => run.conclusion === 'success');
const range = `${baseline.headSha.slice(0, 7)}..${redRun.headSha.slice(0, 7)}`;
const historyFrom = (first) => [first, ...runs.slice(redIndex + 1)];

// A stand-in for `gh` that answers from files and writes down every call.
function status({ list = historyFrom(redRun), jobs = failedJobs, rerunExit = 0, listExit = 0, args = ['--json'] } = {}) {
  const directory = mkdtempSync(path.join(tmpdir(), 'ci-develop-status-'));
  writeFileSync(path.join(directory, 'runs.json'), typeof list === 'string' ? list : JSON.stringify(list));
  writeFileSync(path.join(directory, 'jobs.json'), jobs);
  writeFileSync(path.join(directory, 'calls'), '');
  const gh = path.join(directory, 'gh');
  writeFileSync(
    gh,
    `#!/bin/sh
echo "$*" >> '${directory}/calls'
case "$1 $2" in
  'run list') [ ${listExit} -eq 0 ] || { echo 'HTTP 502' >&2; exit ${listExit}; }; cat '${directory}/runs.json' ;;
  'run view') cat '${directory}/jobs.json' ;;
  'run rerun') [ ${rerunExit} -eq 0 ] || echo 'already running' >&2; exit ${rerunExit} ;;
  *) echo "unexpected: $*" >&2; exit 9 ;;
esac
`,
  );
  chmodSync(gh, 0o755);
  const result = spawnSync(process.execPath, [script, ...args], {
    env: { PATH: `${directory}${path.delimiter}${process.env.PATH}` },
    encoding: 'utf8',
  });
  assert.doesNotMatch(result.stderr, /Cannot find module/, 'the script must exist');
  assert.equal(result.status, 0, result.stderr);
  const calls = readFileSync(path.join(directory, 'calls'), 'utf8').split('\n').filter(Boolean);
  return {
    answer: args.includes('--json') ? JSON.parse(result.stdout) : undefined,
    stdout: result.stdout,
    reruns: calls.filter((call) => call.startsWith('run rerun')),
    calls,
  };
}

test('A_verdict_that_succeeded_is_green', () => {
  const { answer, reruns } = status({ list: runs.filter((run) => run.conclusion === 'success'), jobs: recorded('jobs-green') });
  assert.equal(answer.state, 'green');
  assert.deepEqual(answer.failingJobs, []);
  assert.deepEqual(reruns, []);
});

test('A_first_failure_starts_the_one_re_run_and_reads_rerunning', () => {
  const { answer, reruns } = status();
  assert.equal(answer.state, 'rerunning');
  assert.deepEqual(reruns, [`run rerun ${redRun.databaseId} --failed`]);
});

test('A_re_run_that_is_already_going_is_not_started_twice', () => {
  const { answer, reruns } = status({ list: historyFrom({ ...redRun, attempt: 2, status: 'in_progress', conclusion: '' }) });
  assert.equal(answer.state, 'rerunning');
  assert.equal(answer.run.id, redRun.databaseId);
  assert.deepEqual(reruns, []);
});

test('A_failure_on_the_second_attempt_is_red_with_its_jobs_and_commits', () => {
  const { answer, reruns } = status({ list: historyFrom({ ...redRun, attempt: 2 }) });
  assert.deepEqual(answer, {
    state: 'red',
    branch: 'develop',
    run: { id: redRun.databaseId, attempt: 2, event: redRun.event, headSha: redRun.headSha, url: redRun.url },
    failingJobs: ['integration tests (Docker) (4/4)'],
    commits: range,
  });
  assert.deepEqual(reruns, []);
});

test('A_run_that_failed_only_on_the_report_only_render_leg_gate_is_green', () => {
  const { answer, reruns } = status({ jobs: recorded('jobs-render-leg-gate-only') });
  assert.equal(answer.state, 'green');
  assert.deepEqual(reruns, []);
});

test('A_cancelled_run_is_skipped', () => {
  const cancelled = { ...redRun, databaseId: 1, attempt: 2, conclusion: 'cancelled', createdAt: '2026-12-31T00:00:00Z' };
  const { answer } = status({ list: [cancelled, ...historyFrom({ ...redRun, attempt: 2 })] });
  assert.equal(answer.state, 'red');
  assert.equal(answer.run.id, redRun.databaseId);
});

test('A_first_attempt_still_running_does_not_hide_the_last_finished_run', () => {
  const running = { ...redRun, databaseId: 1, status: 'in_progress', conclusion: '', createdAt: '2026-12-31T00:00:00Z' };
  const { answer } = status({ list: [running, ...historyFrom({ ...redRun, attempt: 2 })] });
  assert.equal(answer.state, 'red');
});

test('A_pull_request_run_says_nothing_about_develop', () => {
  const pullRequest = { ...redRun, databaseId: 1, event: 'pull_request', createdAt: '2026-12-31T00:00:00Z' };
  const { answer } = status({ list: [pullRequest, ...historyFrom({ ...redRun, attempt: 2 })] });
  assert.equal(answer.run.id, redRun.databaseId);
});

test('An_older_failure_is_not_re_run_once_a_newer_run_is_green', () => {
  const newer = { ...baseline, databaseId: 1, createdAt: '2026-12-31T00:00:00Z' };
  const { answer, reruns } = status({ list: [newer, ...historyFrom(redRun)], jobs: recorded('jobs-green') });
  assert.equal(answer.state, 'green');
  assert.deepEqual(reruns, []);
});

test('An_API_error_is_unknown_and_starts_nothing', () => {
  const { answer, reruns } = status({ listExit: 1 });
  assert.equal(answer.state, 'unknown');
  assert.match(answer.reason, /HTTP 502/);
  assert.deepEqual(reruns, []);
});

test('An_answer_that_is_not_JSON_is_unknown', () => {
  assert.equal(status({ list: 'not json' }).answer.state, 'unknown');
});

test('No_full_run_is_unknown', () => {
  assert.equal(status({ list: [] }).answer.state, 'unknown');
});

test('A_run_without_a_verdict_is_unknown_and_not_green', () => {
  const { answer, reruns } = status({ jobs: '{"jobs":[]}' });
  assert.equal(answer.state, 'unknown');
  assert.deepEqual(reruns, []);
});

test('A_re_run_that_could_not_be_started_is_unknown_and_not_rerunning', () => {
  const { answer } = status({ rerunExit: 1 });
  assert.equal(answer.state, 'unknown');
  assert.match(answer.reason, /already running/);
});

test('The_command_asks_about_develop_unless_told_another_branch', () => {
  assert.match(status().calls[0], /--branch develop /);
  assert.match(status({ args: ['--json', '--branch', 'throwaway/x'] }).calls[0], /--branch throwaway\/x /);
});

test('Without_json_it_prints_the_state_the_failing_jobs_and_the_commits', () => {
  const { stdout } = status({ list: historyFrom({ ...redRun, attempt: 2 }), args: [] });
  assert.match(stdout, /^develop: red$/m);
  assert.match(stdout, /integration tests \(Docker\) \(4\/4\)/);
  assert.ok(stdout.includes(range));
});
