// Spec 506 T004. `measureRun({ run, workflow })` is a pure function over the
// JSON of `gh run view --json jobs,createdAt,updatedAt,headSha` and the text of
// that run's `ci.yml`; the CLI (`ci-run-metrics.mjs <run-id>… [--json]`) only
// fetches and prints, so it is not run here.
//
// The fixtures are trimmed: the run keeps each job's name, status, conclusion
// and timestamps (steps dropped); the workflow keeps each job's key, name and
// `needs` (the only parts the measurement reads).

import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import path from 'node:path';
import test from 'node:test';

const here = path.dirname(fileURLToPath(import.meta.url));
const fixtures = path.join(here, 'fixtures', 'ci-run-metrics');

const baselineRun = JSON.parse(readFileSync(path.join(fixtures, 'run-43754486129.json'), 'utf8'));
const baselineWorkflow = readFileSync(path.join(fixtures, 'ci-709915b5.yml'), 'utf8');

async function measureRun(input) {
  const module = await import('./ci-run-metrics.mjs');
  return module.measureRun(input);
}

const near = (actual, expected) =>
  assert.ok(Math.abs(actual - expected) <= 0.05, `${actual} is not within 0.05 of ${expected}`);

const smallWorkflow = `name: CI
jobs:
  changes:
    name: changes
  backend:
    name: backend
    needs: [changes]
  shards:
    name: shard \${{ matrix.shard }}/2
    needs: [backend, changes]
  gate:
    name: gate
    needs: [shards]
`;

function job(name, conclusion, startedAt, completedAt) {
  return { name, status: 'completed', conclusion, startedAt, completedAt };
}

function smallRun(jobs) {
  return { createdAt: '2026-01-01T00:00:00Z', updatedAt: '2026-01-01T00:30:00Z', headSha: 'abc', jobs };
}

test('Run_43754486129_has_16_jobs', async () => {
  const metrics = await measureRun({ run: baselineRun, workflow: baselineWorkflow });
  assert.equal(metrics.jobs, 16);
});

test('Run_43754486129_has_a_critical_path_of_35_9_minutes', async () => {
  const metrics = await measureRun({ run: baselineRun, workflow: baselineWorkflow });
  near(metrics.criticalPathMinutes, 35.9);
});

test('Run_43754486129_has_a_wall_clock_of_37_6_minutes', async () => {
  const metrics = await measureRun({ run: baselineRun, workflow: baselineWorkflow });
  near(metrics.wallClockMinutes, 37.6);
});

test('Run_43754486129_has_120_3_runner_minutes', async () => {
  const metrics = await measureRun({ run: baselineRun, workflow: baselineWorkflow });
  near(metrics.runnerMinutes, 120.3);
});

test('Skipped_jobs_are_not_counted_and_cost_nothing', async () => {
  const run = smallRun([
    job('changes', 'success', '2026-01-01T00:00:00Z', '2026-01-01T00:01:00Z'),
    job('backend', 'success', '2026-01-01T00:01:00Z', '2026-01-01T00:11:00Z'),
    job('shard 1/2', 'skipped', '2026-01-01T00:11:00Z', '2026-01-01T00:11:00Z'),
    job('shard 2/2', 'skipped', '2026-01-01T00:11:00Z', '2026-01-01T00:11:00Z'),
    job('gate', 'skipped', '2026-01-01T00:11:00Z', '2026-01-01T00:11:00Z'),
  ]);

  const metrics = await measureRun({ run, workflow: smallWorkflow });

  assert.equal(metrics.jobs, 2);
  near(metrics.runnerMinutes, 11);
});

test('Matrix_jobs_map_to_their_job_key_and_the_slowest_instance_weighs_the_path', async () => {
  const run = smallRun([
    job('changes', 'success', '2026-01-01T00:00:00Z', '2026-01-01T00:01:00Z'),
    job('backend', 'success', '2026-01-01T00:01:00Z', '2026-01-01T00:11:00Z'),
    job('shard 1/2', 'success', '2026-01-01T00:11:00Z', '2026-01-01T00:16:00Z'),
    job('shard 2/2', 'success', '2026-01-01T00:11:00Z', '2026-01-01T00:21:00Z'),
    job('gate', 'success', '2026-01-01T00:21:00Z', '2026-01-01T00:22:00Z'),
  ]);

  const metrics = await measureRun({ run, workflow: smallWorkflow });

  assert.equal(metrics.byKey.shards.instances, 2);
  near(metrics.byKey.shards.minutes, 10);
  near(metrics.criticalPathMinutes, 1 + 10 + 10 + 1);
  near(metrics.runnerMinutes, 1 + 10 + 5 + 10 + 1);
});

test('A_job_cancelled_before_it_started_contributes_zero', async () => {
  const run = smallRun([
    job('changes', 'success', '2026-01-01T00:00:00Z', '2026-01-01T00:01:00Z'),
    job('backend', 'cancelled', '0001-01-01T00:00:00Z', '2026-01-01T00:02:00Z'),
  ]);

  const metrics = await measureRun({ run, workflow: smallWorkflow });

  near(metrics.byKey.backend.minutes, 0);
  near(metrics.runnerMinutes, 1);
  near(metrics.criticalPathMinutes, 1);
});

test('The_report_only_render_leg_gate_is_off_the_critical_path_but_still_costs_runner_minutes', async () => {
  const metrics = await measureRun({ run: baselineRun, workflow: baselineWorkflow });
  assert.ok(metrics.byKey['render-leg-gate'].minutes > 0);
  assert.ok(metrics.criticalPathMinutes < 36.0);
});
