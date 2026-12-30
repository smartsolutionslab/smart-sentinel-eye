import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import { decide } from './ci-main-gate.mjs';

const verdict = (mode, conclusion, completedAt) => ({ mode, conclusion, completedAt });
const EARLY = '2026-12-30T10:00:00Z';
const LATE = '2026-12-30T11:00:00Z';

test('A_green_full_run_lets_the_pull_request_through', () => {
  assert.equal(decide({ verdicts: [verdict('full', 'success', EARLY)], isRunning: false }).state, 'pass');
});

test('A_green_selective_run_is_not_enough_for_main', () => {
  const decision = decide({ verdicts: [verdict('selective', 'success', EARLY)], isRunning: false });

  assert.equal(decision.state, 'fail');
  assert.match(decision.reason, /no full run/);
});

test('A_commit_without_any_verdict_is_refused', () => {
  assert.equal(decide({ verdicts: [], isRunning: false }).state, 'fail');
});

test('A_verdict_whose_mode_cannot_be_read_is_not_a_full_run', () => {
  assert.equal(decide({ verdicts: [verdict(undefined, 'success', EARLY)], isRunning: false }).state, 'fail');
});

test('A_run_in_progress_is_waited_for', () => {
  assert.equal(decide({ verdicts: [verdict('selective', 'success', EARLY)], isRunning: true }).state, 'wait');
});

test('The_newest_full_run_decides_in_both_directions', () => {
  const redLast = [verdict('full', 'failure', LATE), verdict('full', 'success', EARLY)];
  const greenLast = [verdict('full', 'failure', EARLY), verdict('full', 'success', LATE)];

  assert.equal(decide({ verdicts: redLast, isRunning: false }).state, 'fail');
  assert.equal(decide({ verdicts: greenLast, isRunning: false }).state, 'pass');
});

test('A_newer_selective_run_does_not_hide_a_green_full_run', () => {
  const verdicts = [verdict('full', 'success', EARLY), verdict('selective', 'success', LATE)];

  assert.equal(decide({ verdicts, isRunning: false }).state, 'pass');
});

const workflow = readFileSync(new URL('../.github/workflows/main-gate.yml', import.meta.url), 'utf8');

test('The_gate_runs_when_a_pull_request_is_retargeted_to_main', () => {
  const on = workflow.slice(workflow.indexOf('\non:'), workflow.indexOf('\npermissions:'));

  assert.match(on, /branches: \[main\]/);
  for (const type of ['opened', 'synchronize', 'reopened', 'edited']) assert.match(on, new RegExp(`\\b${type}\\b`));
});

test('The_gate_cannot_be_skipped_or_left_green_on_failure', () => {
  // A skipped required check counts as passed.
  assert.doesNotMatch(workflow, /^\s*(- )?if:/m);
  assert.doesNotMatch(workflow, /continue-on-error/);
  assert.match(workflow, /^ {4}name: main gate$/m);
});

test('The_gate_has_no_write_access', () => {
  assert.doesNotMatch(workflow, /: write/);
});
