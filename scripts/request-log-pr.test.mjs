// Guard for the --pr and --runs modes of scripts/request-log-compare.mjs: which two CI runs are compared.
//
// `gh` and `git` are replaced by the executables in scripts/fixtures/request-log/ (fake-gh.mjs, fake-git.mjs),
// prepended to PATH. They answer from a scenario file and append every call to a log, so a test sees what the
// program asked and in which order. The environment sets the poll interval and bound the program reads:
//   REQUEST_LOG_POLL_MILLISECONDS (default 15000), REQUEST_LOG_POLL_LIMIT (default 40).

import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { chmodSync, mkdirSync, mkdtempSync, readFileSync, readdirSync, rmSync, statSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import test, { after } from 'node:test';

const here = path.dirname(fileURLToPath(import.meta.url));
const script = path.join(here, 'request-log-compare.mjs');
const fakes = path.join(here, 'fixtures', 'request-log');

const scratch = mkdtempSync(path.join(tmpdir(), 'request-log-pr-'));
after(() => rmSync(scratch, { recursive: true, force: true }));

let counter = 0;
const freshDirectory = () => {
  const directory = path.join(scratch, String(counter++));
  mkdirSync(directory, { recursive: true });
  return directory;
};

const tip = 'a'.repeat(40);
const head = 'b'.repeat(40);
const parent = 'c'.repeat(40);
const staleTip = 'd'.repeat(40);
const elsewhere = 'e'.repeat(40);
const number = '42';
const branch = `ci-base/534-${number}`;
const names = [1, 2, 3, 4].map((shard) => `integration-test-results-${shard}-of-4`);

/** One run's four shard artifacts on disk: a trx with one passing test and a log with one request per shard. */
function runDirectory(requestPath = '/layouts', overrides = {}) {
  const directory = freshDirectory();
  names.forEach((name, index) => {
    const results = path.join(directory, name, 'tests', 'Integration.Tests', 'TestResults');
    mkdirSync(path.join(results, 'request-log'), { recursive: true });
    const test = `SmartSentinelEye.Integration.Tests.Shard${index + 1}.Tests.Does_${index + 1}`;
    const separator = test.lastIndexOf('.');
    writeFileSync(
      path.join(results, 'integration.trx'),
      '<?xml version="1.0" encoding="utf-8"?><TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">'
        + `<Results><UnitTestResult executionId="e" testId="t" testName="${test}" outcome="Passed" /></Results>`
        + `<TestDefinitions><UnitTest name="${test}" id="t"><Execution id="e" />`
        + `<TestMethod className="${test.slice(0, separator)}" name="${test.slice(separator + 1)}" /></UnitTest></TestDefinitions></TestRun>`,
    );
    const request = { test, invocation: 1, seq: 1, method: 'POST', path: requestPath, query: '', target: 'api', headers: {}, body: { name: 'wall' }, ...overrides };
    writeFileSync(
      path.join(results, 'request-log', `shard-${index + 1}.jsonl`),
      `${JSON.stringify(request)}\n${JSON.stringify({ end: true, test, invocation: 1, unscoped: 0 })}\n`,
    );
  });
  return directory;
}

/** The four artifacts of a run, ids `first` to `first + 3`. `options` can expire or drop one, or add a stale duplicate. */
function artifactsOf(directory, first, options = {}) {
  const artifacts = names.map((name, index) => ({
    id: first + index,
    name,
    created_at: '2026-01-02T00:00:00Z',
    expired: options.expired === index,
    dir: path.join(directory, name),
  }));
  const kept = options.drop === undefined ? artifacts : artifacts.filter((_, index) => index !== options.drop);
  return options.stale === undefined ? kept : [...kept, { ...options.stale, name: names[1], created_at: '2026-01-01T00:00:00Z' }];
}

const run = (id, overrides) => ({
  databaseId: id,
  event: 'push',
  conclusion: 'success',
  status: 'completed',
  headSha: tip,
  headBranch: 'develop',
  createdAt: '@before',
  ...overrides,
});
const baseRun = run(100);
const sliceRun = run(200, { event: 'pull_request', headSha: head, headBranch: 'feature' });
const dispatched = (id, overrides) => run(id, { event: 'workflow_dispatch', headBranch: branch, createdAt: '@dispatch', ...overrides });

/** A scenario in which a one-commit pull request is rebased on the tip and both runs are complete. */
function scenario(overrides = {}) {
  const baseDirectory = runDirectory();
  const sliceDirectory = runDirectory();
  return {
    head,
    git: { tip, staleTip, head, parent: tip, mergeBase: tip, changed: ['src/Foo/Bar.cs'] },
    runs: [baseRun, sliceRun],
    artifacts: { 100: artifactsOf(baseDirectory, 7001), 200: artifactsOf(sliceDirectory, 8001) },
    branchBefore: [],
    branchAfter: [[]],
    ...overrides,
  };
}

function world(scenarioValue) {
  const directory = freshDirectory();
  const bin = path.join(directory, 'bin');
  mkdirSync(bin);
  for (const tool of ['gh', 'git']) {
    writeFileSync(path.join(bin, tool), `#!/bin/sh\nexec "${process.execPath}" "${path.join(fakes, `fake-${tool}.mjs`)}" "$@"\n`);
    chmodSync(path.join(bin, tool), 0o755);
  }
  const files = { FAKE_SCENARIO: path.join(directory, 'scenario.json'), FAKE_STATE: path.join(directory, 'state.json'), FAKE_LOG: path.join(directory, 'calls.jsonl') };
  writeFileSync(files.FAKE_SCENARIO, JSON.stringify(scenarioValue));
  writeFileSync(files.FAKE_LOG, '');

  return {
    invoke(argumentsList, env = {}, timeout = 30_000) {
      rmSync(files.FAKE_STATE, { force: true });
      const outcome = spawnSync(process.execPath, [script, ...argumentsList], {
        encoding: 'utf8',
        timeout,
        env: {
          ...process.env,
          ...files,
          PATH: `${bin}${path.delimiter}${process.env.PATH}`,
          REQUEST_LOG_POLL_MILLISECONDS: '20',
          REQUEST_LOG_POLL_LIMIT: '5',
          ...env,
        },
      });
      return outcome;
    },
    calls: () => readFileSync(files.FAKE_LOG, 'utf8').split('\n').filter(Boolean).map((line) => JSON.parse(line)),
  };
}

const pullRequest = (out) => ['--pr', number, '--out', out];
const freshOut = () => path.join(freshDirectory(), 'out');
const called = (calls, tool, ...prefix) => calls.filter((call) => call.tool === tool && prefix.every((word, index) => call.args[index] === word));
const report = (outcome) => `${outcome.stdout}\n${outcome.stderr}`;

// C1: the base is the tip of develop, whatever the shape of the pull request's own history.
test('a multi-commit pull request rebased on the tip is compared against the run of that tip', () => {
  const sandbox = world(scenario({ git: { tip, staleTip, head, parent, mergeBase: tip } }));

  const outcome = sandbox.invoke(pullRequest(freshOut()));

  assert.equal(outcome.status, 0, report(outcome));
  assert.ok(outcome.stdout.includes('run 100'), 'the base is the develop run of the tip');
  assert.ok(outcome.stdout.includes('run 200'), 'the slice is the pull request run');
});

test('develop and the pull request head are fetched before any rev-parse, and head^ is never asked for', () => {
  const sandbox = world(scenario());

  sandbox.invoke(pullRequest(freshOut()));

  const calls = sandbox.calls().filter((call) => call.tool === 'git');
  const firstRevParse = calls.findIndex((call) => call.args[0] === 'rev-parse');
  const fetched = calls.slice(0, firstRevParse).flatMap((call) => (call.args[0] === 'fetch' ? call.args : []));
  assert.ok(firstRevParse > 0 && fetched.includes('develop'), `develop is fetched first: ${JSON.stringify(calls)}`);
  assert.ok(fetched.some((argument) => argument.includes(head) || /pull\/\d+\/head/.test(argument)), 'the head is fetched first');
  assert.ok(!calls.some((call) => call.args.some((argument) => argument.endsWith('^'))), 'head^ is not used');
});

test('a pull request whose merge base is not the tip of develop is refused with rebase first and exit 2', () => {
  const sandbox = world(scenario({ git: { tip, staleTip, head, parent: elsewhere, mergeBase: elsewhere } }));

  const outcome = sandbox.invoke(pullRequest(freshOut()));

  assert.equal(outcome.status, 2, report(outcome));
  assert.match(outcome.stderr, /rebase first/);
});

// C2: a develop run is the base only when it holds all four integration artifacts, unexpired.
const incompleteBases = [
  ['an expired artifact', { expired: 3 }],
  ['a missing artifact', { drop: 2 }],
];
for (const [description, options] of incompleteBases) {
  test(`a successful develop run with ${description} is not the base, a base run is dispatched`, () => {
    const dispatchedDirectory = runDirectory();
    const sandbox = world(scenario({
      artifacts: {
        100: artifactsOf(runDirectory(), 7001, options),
        200: artifactsOf(runDirectory(), 8001),
        300: artifactsOf(dispatchedDirectory, 9001),
      },
      branchAfter: [[dispatched(300)]],
    }));

    const outcome = sandbox.invoke(pullRequest(freshOut()));

    assert.equal(outcome.status, 0, report(outcome));
    assert.equal(called(sandbox.calls(), 'gh', 'workflow', 'run').length, 1, 'a base run is dispatched');
    assert.ok(outcome.stdout.includes('run 300'), 'the dispatched run is the base');
    assert.equal(called(sandbox.calls(), 'git', 'push').filter((call) => call.args.includes('--delete')).length, 1, 'the branch is deleted');
  });
}

// C3: only a run that this dispatch created is accepted, and the wait has a bound.
const dispatchScenario = (branchAfter) => scenario({
  runs: [sliceRun],
  artifacts: { 200: artifactsOf(runDirectory(), 8001), 301: artifactsOf(runDirectory(), 9001), 250: [] },
  branchBefore: [dispatched(250, { createdAt: '@before' })],
  branchAfter,
});

test('a workflow_dispatch run on the branch created before the dispatch is not the base', () => {
  const stale = dispatched(250, { createdAt: '@before' });
  const sandbox = world(dispatchScenario([[stale], [stale], [dispatched(301), stale]]));

  const outcome = sandbox.invoke(pullRequest(freshOut()), {}, 120_000);

  assert.equal(outcome.status, 0, report(outcome));
  assert.ok(outcome.stdout.includes('run 301'), report(outcome));
});

test('a run on the branch whose head is not the tip is not the base', () => {
  const wrong = dispatched(260, { headSha: elsewhere });
  const sandbox = world(dispatchScenario([[wrong], [wrong, dispatched(301)]]));

  const outcome = sandbox.invoke(pullRequest(freshOut()), {}, 120_000);

  assert.equal(outcome.status, 0, report(outcome));
  assert.ok(outcome.stdout.includes('run 301'), report(outcome));
});

test('when no dispatched run appears within the poll bound it exits 2 naming the branch and removes it', () => {
  const sandbox = world(dispatchScenario([[]]));

  const outcome = sandbox.invoke(pullRequest(freshOut()), { REQUEST_LOG_POLL_MILLISECONDS: '10', REQUEST_LOG_POLL_LIMIT: '3' }, 10_000);

  assert.equal(outcome.status, 2, `${report(outcome)} (null means it did not stop within the timeout)`);
  assert.ok(outcome.stderr.includes(branch), outcome.stderr);
  assert.equal(called(sandbox.calls(), 'git', 'push').filter((call) => call.args.includes('--delete')).length, 1, 'the branch is deleted');
});

// C4: the slice is a complete run of the head, from a pull request or a dispatch.
test('a successful workflow_dispatch run of the head with all four artifacts is a slice run', () => {
  const dispatchedSlice = run(210, { event: 'workflow_dispatch', headSha: head, headBranch: 'feature' });
  const sandbox = world(scenario({
    runs: [baseRun, dispatchedSlice],
    artifacts: { 100: artifactsOf(runDirectory(), 7001), 210: artifactsOf(runDirectory(), 8001) },
  }));

  const outcome = sandbox.invoke(pullRequest(freshOut()));

  assert.equal(outcome.status, 0, report(outcome));
  assert.ok(outcome.stdout.includes('run 210'), report(outcome));
});

const dispatchAdvice = /dispatch a full run of the head/i;

test('a pull_request run without all four integration artifacts is no slice, and the message says to dispatch a full run of the head', () => {
  const sandbox = world(scenario({
    artifacts: { 100: artifactsOf(runDirectory(), 7001), 200: artifactsOf(runDirectory(), 8001, { drop: 3 }) },
  }));

  const outcome = sandbox.invoke(pullRequest(freshOut()));

  assert.equal(outcome.status, 2, report(outcome));
  assert.match(outcome.stderr, dispatchAdvice);
});

test('with no run of the head at all the message says to dispatch a full run of the head', () => {
  const sandbox = world(scenario({ runs: [baseRun] }));

  const outcome = sandbox.invoke(pullRequest(freshOut()));

  assert.equal(outcome.status, 2, report(outcome));
  assert.match(outcome.stderr, dispatchAdvice);
});

// C5: one --out serves any number of invocations.
test('running twice with the same --out works and each summary names a fresh directory under it', () => {
  const out = freshOut();
  const sandbox = world(scenario());

  const first = sandbox.invoke(pullRequest(out));
  const second = sandbox.invoke(pullRequest(out));

  assert.equal(first.status, 0, report(first));
  assert.equal(second.status, 0, report(second));
  const directories = readdirSync(out).map((entry) => path.join(out, entry)).filter((entry) => statSync(entry).isDirectory());
  const named = (outcome) => directories.filter((directory) => outcome.stdout.includes(directory));
  assert.equal(named(first).length >= 1 && named(second).length >= 1, true, 'each summary names a directory under --out');
  assert.equal(named(first).some((directory) => named(second).includes(directory)), false, 'the two invocations used different directories');
});

// C6: the newest of several artifacts with one name, and the ids used are reported.
test('with several artifacts of one name the newest is used and the summary lists the artifact id used per name', () => {
  const staleDirectory = runDirectory('/stale');
  const sandbox = world(scenario({
    artifacts: {
      100: artifactsOf(runDirectory(), 7001),
      200: artifactsOf(runDirectory(), 8001, { stale: { id: 8902, dir: path.join(staleDirectory, names[1]) } }),
    },
  }));

  const outcome = sandbox.invoke(pullRequest(freshOut()));

  assert.equal(outcome.status, 0, report(outcome));
  const lines = outcome.stdout.split('\n');
  for (const [index, name] of names.entries()) {
    for (const id of [7001 + index, 8001 + index]) {
      assert.ok(lines.some((line) => line.includes(name) && line.includes(String(id))), `${name} names artifact ${id}`);
    }
  }
  assert.ok(!outcome.stdout.includes('8902'), 'the older artifact is not listed');
});

// C11: a slice that changes the comparison's own inputs cannot be compared by the comparison.
const withChanges = (changed) => scenario({ git: { tip, staleTip, head, parent: tip, mergeBase: tip, changed } });

test('a slice that changes the recorder or the noise register exits 1 without comparing and names the files', () => {
  const changed = [
    'tests/Integration.Tests/Fixtures/RequestLog/RequestLogRoles.cs',
    'tests/Integration.Tests/Fixtures/RequestLog/noise-register.json',
    'src/Foo/Bar.cs',
  ];
  const sandbox = world(withChanges(changed));

  const outcome = sandbox.invoke(pullRequest(freshOut()));

  assert.equal(outcome.status, 1, report(outcome));
  assert.ok(report(outcome).includes(changed[0]) && report(outcome).includes(changed[1]), report(outcome));
  assert.ok(!report(outcome).includes('src/Foo/Bar.cs'), 'only the offending files are named');
  assert.equal(called(sandbox.calls(), 'gh', 'run', 'download').length, 0, 'nothing is downloaded or compared');
});

test('a slice that changes a comparison script exits 1 without comparing and names the file', () => {
  const sandbox = world(withChanges(['scripts/request-log-classify.mjs']));

  const outcome = sandbox.invoke(pullRequest(freshOut()));

  assert.equal(outcome.status, 1, report(outcome));
  assert.ok(report(outcome).includes('scripts/request-log-classify.mjs'), report(outcome));
  assert.equal(called(sandbox.calls(), 'gh', 'run', 'download').length, 0);
});

// Wire files are slice-supplied inputs.
test('a slice that changes only a wire file is still compared', () => {
  const sandbox = world(withChanges(['tests/Integration.Tests/Builders/Layouts/CreateLayoutBody.wire.json']));

  const outcome = sandbox.invoke(pullRequest(freshOut()));

  assert.equal(outcome.status, 0, report(outcome));
});

// The rules come from the pull request's head, whatever checkout runs the program.
const registerPath = 'tests/Integration.Tests/Fixtures/RequestLog/noise-register.json';
const wirePath = 'tests/Integration.Tests/Builders/Foo/OnlyInHead.wire.json';
const emptyRegister = JSON.stringify({ entries: [] });

const compareAtHead = (files, baseDirectory, sliceDirectory) =>
  world(scenario({
    git: { tip, staleTip, head, parent: tip, mergeBase: tip, changed: [], files },
    artifacts: { 100: artifactsOf(baseDirectory, 7001), 200: artifactsOf(sliceDirectory, 8001) },
  })).invoke(pullRequest(freshOut()));

test('a wire file that only the pull request head has is applied', () => {
  const wire = { method: 'POST', path: '/only-in-head', absentEqualsNull: ['note'], verbatim: [] };

  const outcome = compareAtHead(
    { [registerPath]: emptyRegister, [wirePath]: JSON.stringify(wire) },
    runDirectory('/only-in-head'),
    runDirectory('/only-in-head', { body: { name: 'wall', note: null } }),
  );

  assert.equal(outcome.status, 0, report(outcome));
  assert.match(outcome.stdout, /\| allowed \| 4 \|/);
});

test('a wire file that only the local checkout has is not applied', () => {
  const local = JSON.parse(readFileSync(path.join(here, '..', 'tests', 'Integration.Tests', 'Builders', 'LayoutComposition', 'CreateLayoutBody.wire.json'), 'utf8'));
  assert.ok(local.path === '/layouts' && local.absentEqualsNull.includes('tiles[].overlayIdentifier'), 'the checkout allows this difference');

  const outcome = compareAtHead(
    { [registerPath]: emptyRegister },
    runDirectory('/layouts', { body: { tiles: [{ camera: 'a' }] } }),
    runDirectory('/layouts', { body: { tiles: [{ camera: 'a', overlayIdentifier: null }] } }),
  );

  assert.equal(outcome.status, 1, report(outcome));
});

test('the noise register is the one of the pull request head', () => {
  const entries = [1, 2, 3, 4].map((shard) => ({ test: `SmartSentinelEye.Integration.Tests.Shard${shard}.Tests.Does_${shard}`, class: 'if-match-value' }));

  const outcome = compareAtHead(
    { [registerPath]: JSON.stringify({ entries }) },
    runDirectory('/layouts', { headers: { 'if-match': '"0"' } }),
    runDirectory('/layouts', { headers: { 'if-match': '"1"' } }),
  );

  assert.equal(outcome.status, 0, report(outcome));
  assert.match(outcome.stdout, /\| register \| 4 \|/);
});

test('the summary names the commit the rules were read at', () => {
  const outcome = world(scenario()).invoke(pullRequest(freshOut()));

  assert.equal(outcome.status, 0, report(outcome));
  assert.ok(outcome.stdout.includes(head), report(outcome));
});
