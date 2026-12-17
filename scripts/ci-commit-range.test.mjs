// Spec 506 phase 6, IR-4 (Scenario 1.4). On a push or schedule run the verdict summary says which
// commits the run covers: "since the last green full run". Best effort, never part of the decision.
//
//   commitRangeLine({ runs, headSha }) -> string
//     runs     the JSON of `gh run list --workflow ci.yml --json databaseId,headSha,conclusion,event,createdAt`,
//              in any order
//     headSha  the commit of the run being summarised; that run is never its own baseline
//   A green full run is the newest run (by createdAt) with conclusion 'success' and event push, schedule
//   or workflow_dispatch: a pull_request run is selective, so it is never a baseline.
//   Line: `Commits since the last green full run: <7-char baseline sha>..<7-char head sha>`
//   With no baseline, or runs that are not a list: `Commits since the last green full run: unknown`
//
//   CLI `node scripts/ci-commit-range.mjs`: env HEAD_SHA, GITHUB_STEP_SUMMARY (appended to, else stdout),
//   and `gh` on PATH. Any failure of the lookup prints the `unknown` line and exits 0.

import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { chmodSync, mkdtempSync, readFileSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { fileURLToPath } from 'node:url';
import path from 'node:path';
import test from 'node:test';

const script = path.join(path.dirname(fileURLToPath(import.meta.url)), 'ci-commit-range.mjs');
const headSha = 'f'.repeat(40);

async function commitRangeLine(input) {
  const module = await import('./ci-commit-range.mjs');
  return module.commitRangeLine(input);
}

const run = (sha, conclusion, event, createdAt) => ({
  databaseId: 1,
  headSha: sha.repeat(40),
  conclusion,
  event,
  createdAt,
});

test('The_line_names_the_range_from_the_newest_green_push_run_to_the_head', async () => {
  const runs = [
    run('a', 'success', 'push', '2026-12-10T10:00:00Z'),
    run('b', 'success', 'push', '2026-12-12T10:00:00Z'),
    run('c', 'failure', 'push', '2026-12-13T10:00:00Z'),
  ];
  assert.equal(await commitRangeLine({ runs, headSha }), 'Commits since the last green full run: bbbbbbb..fffffff');
});

test('A_green_scheduled_run_is_a_baseline', async () => {
  const runs = [run('d', 'success', 'schedule', '2026-12-12T02:17:00Z')];
  assert.equal(await commitRangeLine({ runs, headSha }), 'Commits since the last green full run: ddddddd..fffffff');
});

test('A_green_pull_request_run_is_not_a_baseline_because_it_was_selective', async () => {
  const runs = [
    run('a', 'success', 'push', '2026-12-10T10:00:00Z'),
    run('e', 'success', 'pull_request', '2026-12-14T10:00:00Z'),
  ];
  assert.equal(await commitRangeLine({ runs, headSha }), 'Commits since the last green full run: aaaaaaa..fffffff');
});

test('The_run_being_summarised_is_never_its_own_baseline', async () => {
  const runs = [
    run('a', 'success', 'push', '2026-12-10T10:00:00Z'),
    { ...run('f', 'success', 'push', '2026-12-15T10:00:00Z') },
  ];
  assert.equal(await commitRangeLine({ runs, headSha }), 'Commits since the last green full run: aaaaaaa..fffffff');
});

test('With_no_green_full_run_the_line_says_unknown', async () => {
  const runs = [run('a', 'failure', 'push', '2026-12-10T10:00:00Z')];
  assert.equal(await commitRangeLine({ runs, headSha }), 'Commits since the last green full run: unknown');
});

test('Runs_that_are_not_a_list_say_unknown_instead_of_throwing', async () => {
  assert.equal(await commitRangeLine({ runs: undefined, headSha }), 'Commits since the last green full run: unknown');
});

function runCli(ghScript, { ref = 'develop' } = {}) {
  const directory = mkdtempSync(path.join(tmpdir(), 'ci-commit-range-'));
  const fakeGh = path.join(directory, 'gh');
  writeFileSync(fakeGh, `#!/bin/sh\n${ghScript}\n`);
  chmodSync(fakeGh, 0o755);
  const summaryPath = path.join(directory, 'summary.md');
  writeFileSync(summaryPath, '');
  const env = { PATH: `${directory}${path.delimiter}${process.env.PATH}`, HEAD_SHA: headSha, GITHUB_STEP_SUMMARY: summaryPath, GH_TOKEN: 'x', GITHUB_REPOSITORY: 'o/r' };
  if (ref !== undefined) env.GITHUB_REF_NAME = ref;
  const result = spawnSync(process.execPath, [script], {
    env,
    encoding: 'utf8',
  });
  assert.doesNotMatch(result.stderr, /Cannot find module/, 'the script must exist');
  return { status: result.status, summary: readFileSync(summaryPath, 'utf8'), directory };
}

test('The_cli_appends_the_range_line_to_the_step_summary', () => {
  const runs = JSON.stringify([run('a', 'success', 'push', '2026-12-10T10:00:00Z')]);
  const { status, summary } = runCli(`echo '${runs}'`);
  assert.equal(status, 0);
  assert.match(summary, /^Commits since the last green full run: aaaaaaa\.\.fffffff$/m);
});

test('A_failed_lookup_prints_unknown_and_still_exits_zero', () => {
  const { status, summary } = runCli('echo "HTTP 403" >&2; exit 1');
  assert.equal(status, 0);
  assert.match(summary, /^Commits since the last green full run: unknown$/m);
});

test('A_lookup_that_prints_garbage_prints_unknown_and_still_exits_zero', () => {
  const { status, summary } = runCli('echo "not json"');
  assert.equal(status, 0);
  assert.match(summary, /^Commits since the last green full run: unknown$/m);
});

const recordingGh = (argvFile) => `printf '%s\\n' "$@" > '${argvFile}'; echo '[]'`;
const recordedArguments = (directory) => readFileSync(path.join(directory, 'argv.txt'), 'utf8').split('\n').filter(Boolean);

function runRecordingCli(env) {
  const directory = mkdtempSync(path.join(tmpdir(), 'ci-commit-range-argv-'));
  const argvFile = path.join(directory, 'argv.txt');
  writeFileSync(argvFile, '');
  const fakeGh = path.join(directory, 'gh');
  writeFileSync(fakeGh, `#!/bin/sh\n${recordingGh(argvFile)}\n`);
  chmodSync(fakeGh, 0o755);
  const summaryPath = path.join(directory, 'summary.md');
  writeFileSync(summaryPath, '');
  const result = spawnSync(process.execPath, [script], {
    env: { PATH: `${directory}${path.delimiter}${process.env.PATH}`, HEAD_SHA: headSha, GITHUB_STEP_SUMMARY: summaryPath, GH_TOKEN: 'x', GITHUB_REPOSITORY: 'o/r', ...env },
    encoding: 'utf8',
  });
  return { status: result.status, summary: readFileSync(summaryPath, 'utf8'), argv: recordedArguments(directory) };
}

test('The_lookup_reads_only_the_runs_of_the_branch_being_summarised', () => {
  const { status, argv } = runRecordingCli({ GITHUB_REF_NAME: 'develop' });
  assert.equal(status, 0);
  const at = argv.indexOf('--branch');
  assert.notEqual(at, -1, `gh run list must be called with --branch, got: ${argv.join(' ')}`);
  assert.equal(argv[at + 1], 'develop');
});

test('The_branch_filter_follows_GITHUB_REF_NAME', () => {
  const { argv } = runRecordingCli({ GITHUB_REF_NAME: 'release/1.2.0' });
  assert.equal(argv[argv.indexOf('--branch') + 1], 'release/1.2.0');
});

for (const [label, env] of [['unset', {}], ['empty', { GITHUB_REF_NAME: '' }]]) {
  test(`A_${label}_GITHUB_REF_NAME_prints_unknown_without_running_an_unscoped_query`, () => {
    const { status, summary, argv } = runRecordingCli(env);
    assert.equal(status, 0);
    assert.match(summary, /^Commits since the last green full run: unknown$/m);
    assert.deepEqual(argv, [], `gh must not be called without a branch, got: ${argv.join(' ')}`);
  });
}
