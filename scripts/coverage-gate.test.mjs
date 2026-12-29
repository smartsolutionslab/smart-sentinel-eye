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

// ---- a run that measures only part of the code ----

const [, second] = assemblies;
const scoped = (rates, coverageScope) => {
  const selection = path.join(mkdtempSync(path.join(tmpdir(), 'coverage-gate-')), 'selection.json');
  writeFileSync(selection, JSON.stringify({ dotnet: { testProjects: [], coverageScope } }));
  return gate(rates, '--selection', selection);
};
const notMeasured = (assembly) => new RegExp(`^${assembly} +not measured on this run \\(not reached by the diff\\)$`, 'm');

test('An_assembly_in_scope_is_gated_at_its_threshold', () => {
  assert.equal(scoped({ [first]: thresholds[first] / 100 }, [first]).status, 0);
  assert.equal(scoped({ [first]: 0.5 }, [first]).status, 1);
});

test('An_assembly_in_scope_that_is_absent_fails', () => {
  const { status, stderr } = scoped({ [second]: 1 }, [first]);
  assert.equal(status, 1);
  assert.ok(stderr.includes(`absent from the coverage report: ${first}.`), stderr);
});

test('An_assembly_in_scope_at_zero_is_still_lost_data', () => {
  assert.match(scoped({ [first]: 0 }, [first]).stderr, /Coverage data was lost/);
});

for (const [name, rates] of [
  ['absent', { [first]: 1 }],
  ['present_below_its_threshold', { [first]: 1, [second]: 0.1 }],
]) {
  test(`An_assembly_out_of_scope_and_${name}_is_named_as_not_measured_and_passes`, () => {
    const { status, stdout } = scoped(rates, [first]);
    assert.equal(status, 0);
    assert.match(stdout, notMeasured(second));
    assert.equal(stdout.match(/not measured on this run/g).length, 19);
  });
}

test('A_scope_that_names_an_assembly_without_a_threshold_fails', () => {
  const { status, stderr } = scoped(atTheGate, ['SmartSentinelEye.Other']);
  assert.notEqual(status, 0);
  assert.match(stderr, /SmartSentinelEye\.Other/);
});

test('With_nothing_in_scope_no_report_is_needed', () => {
  const selection = path.join(mkdtempSync(path.join(tmpdir(), 'coverage-gate-')), 'selection.json');
  writeFileSync(selection, JSON.stringify({ dotnet: { testProjects: [], coverageScope: [] } }));
  const result = spawnSync(process.execPath, [path.join(here, 'coverage-gate.mjs'), '--report', '/nowhere/Cobertura.xml', '--report-directory', 'out', '--selection', selection], { encoding: 'utf8' });
  assert.equal(result.status, 0, result.stderr);
});
