import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { mkdtempSync, readFileSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const thresholds = JSON.parse(readFileSync(path.join(here, 'coverage-thresholds.json'), 'utf8'));
const assemblies = Object.keys(thresholds);
const [first] = assemblies;

const atTheGate = Object.fromEntries(assemblies.map((assembly) => [assembly, thresholds[assembly] / 100]));

function gate(rates, ...extra) {
  const directory = mkdtempSync(path.join(tmpdir(), 'coverage-gate-'));
  const report = path.join(directory, 'Cobertura.xml');
  const packages = Object.entries(rates).map(([name, rate]) => `<package name="${name}" line-rate="${rate}" branch-rate="1" complexity="2"><classes /></package>`);
  writeFileSync(report, `<?xml version="1.0"?>\n<coverage line-rate="0.5"><packages>${packages.join('\n')}</packages></coverage>\n`);
  const result = spawnSync(
    process.execPath,
    [path.join(here, 'coverage-gate.mjs'), '--report', report, '--report-directory', 'out', ...extra],
    { encoding: 'utf8' },
  );
  return { status: result.status, stdout: result.stdout, stderr: result.stderr };
}

const without = (rates, assembly) => Object.fromEntries(Object.entries(rates).filter(([name]) => name !== assembly));

test('Twenty_assemblies_are_gated', () => {
  assert.equal(assemblies.length, 20);
});

test('Every_assembly_at_its_threshold_passes', () => {
  const { status, stdout } = gate(atTheGate);
  assert.equal(status, 0);
  assert.equal(stdout.match(/ {2}PASS$/gm).length, 20);
  assert.ok(stdout.endsWith('\nAll gates pass. Report: out/index.html\n'));
});

test('A_line_reads_as_it_always_has', () => {
  const { stdout } = gate({ ...atTheGate, 'SmartSentinelEye.Shared.Kernel': 0.98765 });
  assert.ok(stdout.includes('\nSmartSentinelEye.Shared.Kernel                        98.8%   (gate >= 90%)  PASS\n'), stdout);
});

test('An_assembly_below_its_threshold_fails_and_is_named', () => {
  const { status, stdout } = gate({ ...atTheGate, [first]: 0.899 });
  assert.equal(status, 1);
  assert.match(stdout, new RegExp(`^${first} .*89\\.9%.*FAIL$`, 'm'));
  assert.ok(stdout.endsWith('\nCoverage gate failed. See report: out/index.html\n'));
});

test('An_absent_assembly_fails_instead_of_being_skipped', () => {
  const { status, stdout, stderr } = gate(without(atTheGate, first));
  assert.equal(status, 1);
  assert.ok(stderr.includes(`absent from the coverage report: ${first}.`), stderr);
  assert.doesNotMatch(stdout, /All gates pass/);
});

test('An_assembly_at_exactly_zero_reads_as_lost_data', () => {
  const { status, stderr } = gate({ ...atTheGate, [first]: 0 });
  assert.equal(status, 1);
  assert.ok(stderr.includes(`Coverage data was lost for: ${first}.`), stderr);
});

test('An_assembly_that_is_not_gated_is_ignored', () => {
  const { status, stdout } = gate({ ...atTheGate, 'SmartSentinelEye.Other': 0.1 });
  assert.equal(status, 0);
  assert.doesNotMatch(stdout, /Other/);
});
