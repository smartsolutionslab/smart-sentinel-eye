// Guard for scripts/request-log-compare.mjs: the comparison of two CI runs' request logs.
//
// A run is a directory holding integration-test-results-<n>-of-4/ for n = 1-4, laid out as
// `gh run download` writes it: a trx and request-log/shard-<n>.jsonl under tests/Integration.Tests/TestResults/.
// Shard 1's trx is scripts/fixtures/request-log/integration.sample.trx, trimmed from a real artifact
// (see that directory's README for the run id).
//
// Shapes these tests fix, because the program did not exist when they were written:
//   - result.tests[] entries carry `test` (method full name) and `outcome` (one of OUTCOMES);
//   - options.noiseRegister and options.wireDirectory name the two committed inputs;
//   - a test's last line is `{ "end": true, "test", "invocation", "unscoped" }`.

import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { copyFileSync, existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import test, { after } from 'node:test';

import { OUTCOMES, compareRuns, summarise } from './request-log-compare.mjs';

const here = path.dirname(fileURLToPath(import.meta.url));
const script = path.join(here, 'request-log-compare.mjs');
const fixtures = path.join(here, 'fixtures', 'request-log');
const sampleTrx = path.join(fixtures, 'integration.sample.trx');
const registerWithEntries = path.join(fixtures, 'noise-register.json');
const emptyRegister = path.join(fixtures, 'empty-noise-register.json');
const wireDirectory = path.join(fixtures, 'wire');

const classPrefix = 'SmartSentinelEye.Integration.Tests';
const camera = `${classPrefix}.CameraCatalog.ChangeCameraAddressIntegrationTests.Correcting_the_address_stores_it_and_advances_the_version`;
const wall = `${classPrefix}.LayoutComposition.WallEndpointsTests.US1_6_Switching_to_the_scene_already_showing_is_a_no_op`;
const realm = `${classPrefix}.Identity.RealmImportMirrorTests.A_test_sides_client_id_const_names_exactly_one_realm_client`;
const alpha = `${classPrefix}.Shard2.AlphaTests.Does_alpha`;
const beta = `${classPrefix}.Shard3.BetaTests.Does_beta`;
const gamma = `${classPrefix}.Shard4.GammaTests.Does_gamma`;

const shardOf = new Map([[camera, 1], [wall, 1], [realm, 1], [alpha, 2], [beta, 3], [gamma, 4]]);
const invocationsOf = new Map([[realm, [1, 2]]]);

const scratch = mkdtempSync(path.join(tmpdir(), 'request-log-compare-'));
after(() => rmSync(scratch, { recursive: true, force: true }));

let counter = 0;
const freshDirectory = () => {
  const directory = path.join(scratch, String(counter++));
  mkdirSync(directory, { recursive: true });
  return directory;
};

function request(overrides = {}) {
  return {
    method: 'POST',
    path: '/layouts',
    query: '',
    target: 'layout-composition-api',
    contentType: 'application/json',
    headers: { authorization: 'jwt:operator' },
    body: { name: 'wall' },
    ...overrides,
  };
}

function lineOf(test, invocation, seq, fields) {
  const { rawBody, ...rest } = fields;
  const text = JSON.stringify({ test, invocation, seq, ...rest, ...(rawBody === undefined ? {} : { body: '__BODY__' }) });
  return rawBody === undefined ? text : text.replace('"__BODY__"', rawBody);
}

function endLine(test, invocation) {
  return JSON.stringify({ end: true, test, invocation, unscoped: 0 });
}

function linesFor(test, requestsByTest) {
  return (invocationsOf.get(test) ?? [1]).flatMap((invocation) => {
    const requests = requestsByTest[test] ?? [request({ path: `/${test.split('.').pop()}` })];
    return [...requests.map((fields, index) => lineOf(test, invocation, index + 1, fields)), endLine(test, invocation)];
  });
}

function trxFor(tests, outcomes) {
  const results = tests.map((name, index) => {
    const outcome = outcomes[name] ?? 'Passed';
    return `<UnitTestResult executionId="e${index}" testId="t${index}" testName="${name}" outcome="${outcome}" />`;
  });
  const definitions = tests.map((name, index) => {
    const separator = name.lastIndexOf('.');
    return `<UnitTest name="${name}" id="t${index}"><Execution id="e${index}" />`
      + `<TestMethod className="${name.slice(0, separator)}" name="${name.slice(separator + 1)}" /></UnitTest>`;
  });
  return '<?xml version="1.0" encoding="utf-8"?>'
    + '<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">'
    + `<Results>${results.join('')}</Results><TestDefinitions>${definitions.join('')}</TestDefinitions></TestRun>`;
}

/**
 * Writes one run. `requests` overrides a test's requests by method name; `failed` lists tests whose trx outcome is
 * Failed (shards 2-4 only, shard 1 carries the real sample); `omitLog` and `omitShard` drop a log or a whole shard;
 * `extraLine` appends a raw line to shard 2's log.
 */
function writeRun(
  directory,
  { requests = {}, failed = [], omitLog = [], omitShard = [], omitTest = [], omitFromTrx = [], addTests = [], extraLine } = {},
) {
  for (const shard of [1, 2, 3, 4]) {
    if (omitShard.includes(shard)) continue;

    const shardDirectory = path.join(directory, `integration-test-results-${shard}-of-4`);
    const results = path.join(shardDirectory, 'tests', 'Integration.Tests', 'TestResults');
    mkdirSync(path.join(results, 'request-log'), { recursive: true });

    const tests = [...shardOf].filter(([, owner]) => owner === shard).map(([name]) => name).concat(shard === 2 ? addTests : []);
    if (shard === 1) {
      copyFileSync(sampleTrx, path.join(results, 'integration.trx'));
    } else {
      const listed = tests.filter((name) => !omitFromTrx.includes(name));
      writeFileSync(path.join(results, 'integration.trx'), trxFor(listed, Object.fromEntries(failed.map((name) => [name, 'Failed']))));
    }

    if (omitLog.includes(shard)) continue;

    const lines = tests.filter((name) => !omitTest.includes(name)).flatMap((name) => linesFor(name, requests));
    if (shard === 2 && extraLine !== undefined) lines.push(extraLine);
    writeFileSync(path.join(results, 'request-log', `shard-${shard}.jsonl`), `${lines.join('\n')}\n`);
  }
  return directory;
}

const options = { noiseRegister: emptyRegister, wireDirectory };

function compare(baseSpec = {}, sliceSpec = {}, extra = {}) {
  return compareRuns(writeRun(freshDirectory(), baseSpec), writeRun(freshDirectory(), sliceSpec), { ...options, ...extra });
}

const outcomeOf = (result, name) => result.tests.find((entry) => entry.test === name)?.outcome;

test('the outcome classes are the seven the merge decision reads', () => {
  assert.deepEqual([...OUTCOMES], ['identical', 'register', 'allowed', 'different', 'incomplete', 'new', 'unlogged']);
});

test('two runs that sent the same requests are identical and exit 0', () => {
  const result = compare();

  assert.equal(outcomeOf(result, camera), 'identical');
  assert.equal(outcomeOf(result, alpha), 'identical');
  assert.deepEqual(
    result.counts,
    { identical: result.tests.length, register: 0, allowed: 0, different: 0, incomplete: 0, new: 0, unlogged: 0 },
  );
  assert.equal(result.exitCode, 0);
  assert.ok(result.tests.length >= 6, `every test of the four shards is joined, saw ${result.tests.length}`);
});

test('every row of a theory is joined, so one method reports each invocation', () => {
  const result = compare();

  assert.equal(result.tests.filter((entry) => entry.test === realm).length, 2);
});

test('consecutive duplicate requests are collapsed before comparing, so a poll count is not a difference', () => {
  const polled = [request({ method: 'GET', path: '/layouts/x', body: undefined })];
  const polledTwice = [...polled, ...polled, ...polled];

  const result = compare({ requests: { [alpha]: polled } }, { requests: { [alpha]: polledTwice } });

  assert.equal(outcomeOf(result, alpha), 'identical');
  assert.equal(result.exitCode, 0);
});

test('a test the noise register names as order is compared as a multiset and reported as register', () => {
  const first = request({ path: '/a' });
  const second = request({ path: '/b' });

  const result = compare(
    { requests: { [wall]: [first, second] } },
    { requests: { [wall]: [second, first] } },
    { noiseRegister: registerWithEntries },
  );

  assert.equal(outcomeOf(result, wall), 'register');
  assert.equal(result.counts.register, 1);
  assert.equal(result.exitCode, 0);
});

test('the same reordering without a register entry is different', () => {
  const first = request({ path: '/a' });
  const second = request({ path: '/b' });

  const result = compare({ requests: { [alpha]: [first, second] } }, { requests: { [alpha]: [second, first] } });

  assert.equal(outcomeOf(result, alpha), 'different');
  assert.equal(result.exitCode, 1);
});

test('a test the register names as poll-count collapses every duplicate, not only consecutive ones', () => {
  const poll = request({ method: 'GET', path: '/poll', body: undefined });
  const write = request({ path: '/write' });

  const result = compare(
    { requests: { [camera]: [poll, write] } },
    { requests: { [camera]: [poll, write, poll] } },
    { noiseRegister: registerWithEntries },
  );

  assert.equal(outcomeOf(result, camera), 'register');
});

test('an absent member against null is allowed when the endpoint has a wire file', () => {
  const absent = request({ body: { name: 'wall' } });
  const explicitNull = request({ body: { name: 'wall', grid: null } });

  const result = compare({ requests: { [alpha]: [absent] } }, { requests: { [alpha]: [explicitNull] } });

  assert.equal(outcomeOf(result, alpha), 'allowed');
  assert.equal(result.counts.allowed, 1);
  assert.equal(result.exitCode, 0);
});

test('an absent member against null is different when no wire file covers the endpoint', () => {
  const absent = request({ body: { name: 'wall' } });
  const explicitNull = request({ body: { name: 'wall', grid: null } });

  const result = compare(
    { requests: { [alpha]: [absent] } },
    { requests: { [alpha]: [explicitNull] } },
    { wireDirectory: freshDirectory() },
  );

  assert.equal(outcomeOf(result, alpha), 'different');
});

test('members sent in another order are allowed outside the verbatim members', () => {
  const result = compare(
    { requests: { [alpha]: [request({ body: { name: 'wall', columns: 3 } })] } },
    { requests: { [alpha]: [request({ body: { columns: 3, name: 'wall' } })] } },
  );

  assert.equal(outcomeOf(result, alpha), 'allowed');
});

test('members sent in another order inside a verbatim member are different', () => {
  const result = compare(
    { requests: { [alpha]: [request({ body: { name: 'wall', elements: { a: 1, b: 2 } } })] } },
    { requests: { [alpha]: [request({ body: { name: 'wall', elements: { b: 2, a: 1 } } })] } },
  );

  assert.equal(outcomeOf(result, alpha), 'different');
});

test('0.5 against 0.50 is different, because numbers are compared by their text', () => {
  const result = compare(
    { requests: { [alpha]: [request({ rawBody: '{"opacity":0.5}' })] } },
    { requests: { [alpha]: [request({ rawBody: '{"opacity":0.50}' })] } },
  );

  assert.equal(outcomeOf(result, alpha), 'different');
  assert.equal(result.exitCode, 1);
});

test('a header a refactor added is different', () => {
  const result = compare(
    { requests: { [alpha]: [request()] } },
    { requests: { [alpha]: [request({ headers: { authorization: 'jwt:operator', 'x-fab': 'fab-1' } })] } },
  );

  assert.equal(outcomeOf(result, alpha), 'different');
  assert.equal(result.counts.different, 1);
  assert.equal(result.exitCode, 1);
});

test('a request the slice no longer sent is different', () => {
  const result = compare(
    { requests: { [alpha]: [request({ path: '/a' }), request({ path: '/b' })] } },
    { requests: { [alpha]: [request({ path: '/a' })] } },
  );

  assert.equal(outcomeOf(result, alpha), 'different');
  assert.equal(result.exitCode, 1);
});

test('a test present in one log only is different and named', () => {
  const result = compare({}, { omitTest: [gamma] });

  assert.equal(outcomeOf(result, gamma), 'different');
  assert.equal(result.exitCode, 1);
  assert.ok(summarise(result).includes(gamma), 'the summary names the test');
});

test('a test that failed in one run is incomplete and exits 2', () => {
  const result = compare({}, { failed: [beta] });

  assert.equal(outcomeOf(result, beta), 'incomplete');
  assert.equal(result.counts.incomplete, 1);
  assert.equal(result.exitCode, 2);
});

test('a missing shard log exits 2', () => {
  const result = compare({}, { omitLog: [3] });

  assert.equal(result.exitCode, 2);
});

test('a missing shard artifact exits 2', () => {
  const result = compare({ omitShard: [4] }, {});

  assert.equal(result.exitCode, 2);
});

test('a malformed log line exits 2', () => {
  const result = compare({}, { extraLine: '{"test": not json' });

  assert.equal(result.exitCode, 2);
});

test('a difference outranks an incomplete test, so the exit code is 1', () => {
  const result = compare(
    { requests: { [alpha]: [request({ path: '/a' })] } },
    { requests: { [alpha]: [request({ path: '/changed' })] }, failed: [beta] },
  );

  assert.equal(result.counts.different >= 1 && result.counts.incomplete >= 1, true);
  assert.equal(result.exitCode, 1);
});

test('the summary counts every outcome and lists the tests that are not identical', () => {
  const result = compare(
    { requests: { [alpha]: [request({ path: '/a' })] } },
    { requests: { [alpha]: [request({ path: '/changed' })] } },
  );

  const summary = summarise(result);

  assert.ok(summary.includes(alpha), 'the changed test is listed');
  assert.ok(!summary.includes(beta), 'an identical test is not listed');
  for (const outcome of OUTCOMES) {
    assert.ok(summary.includes(outcome), `the summary has a count for ${outcome}`);
  }
});

function run(base, slice, extraArguments = []) {
  return spawnSync(process.execPath, [script, base, slice, ...extraArguments], { encoding: 'utf8' });
}

test('invoked on two directories it exits 0 for identical runs', () => {
  const out = path.join(freshDirectory(), 'out');

  const outcome = run(writeRun(freshDirectory()), writeRun(freshDirectory()), ['--out', out]);

  assert.equal(outcome.status, 0, outcome.stderr);
});

test('invoked on two directories it exits 1 for a difference, prints the summary and writes diff.txt', () => {
  const out = path.join(freshDirectory(), 'out');
  const base = writeRun(freshDirectory(), { requests: { [alpha]: [request({ path: '/a' })] } });
  const slice = writeRun(freshDirectory(), { requests: { [alpha]: [request({ path: '/changed' })] } });

  const outcome = run(base, slice, ['--out', out]);

  assert.equal(outcome.status, 1, outcome.stderr);
  assert.ok(outcome.stdout.includes(alpha), outcome.stdout);
  assert.ok(existsSync(path.join(out, 'diff.txt')), 'diff.txt is written');
  assert.ok(readFileSync(path.join(out, 'diff.txt'), 'utf8').includes('/changed'));
});

test('invoked on two directories it exits 2 for a missing shard', () => {
  const out = path.join(freshDirectory(), 'out');

  const outcome = run(writeRun(freshDirectory()), writeRun(freshDirectory(), { omitLog: [2] }), ['--out', out]);

  assert.equal(outcome.status, 2, outcome.stderr);
});

// The name-suffix class and a list of classes in one entry.
const registerOf = (...entries) => {
  const file = path.join(freshDirectory(), 'noise-register.json');
  writeFileSync(file, JSON.stringify({ entries: entries.map(([name, noise]) => ({ test: name, class: noise, runs: [111111, 222222] })) }));
  return file;
};

const named = (name) => request({ body: { name } });

test('a test the register names as name-suffix compares a trailing hex suffix as a value numbered by first appearance, ignoring case', () => {
  const result = compare(
    { requests: { [alpha]: [named('lay-case-5172212'), named('LAY-CASE-5172212')] } },
    { requests: { [alpha]: [named('lay-case-f4ddc1f'), named('LAY-CASE-F4DDC1F')] } },
    { noiseRegister: registerOf([alpha, 'name-suffix']) },
  );

  assert.equal(outcomeOf(result, alpha), 'register');
  assert.equal(result.exitCode, 0);
});

test('a name-suffix test with a changed prefix is different', () => {
  const result = compare(
    { requests: { [alpha]: [named('Line-Edit-cb60d0')] } },
    { requests: { [alpha]: [named('Line-Revert-7219')] } },
    { noiseRegister: registerOf([alpha, 'name-suffix']) },
  );

  assert.equal(outcomeOf(result, alpha), 'different');
});

test('a name-suffix test with a changed prefix case is different', () => {
  const result = compare(
    { requests: { [alpha]: [named('LAY-CASE-f4ddc1f')] } },
    { requests: { [alpha]: [named('lay-case-f4ddc1f')] } },
    { noiseRegister: registerOf([alpha, 'name-suffix']) },
  );

  assert.equal(outcomeOf(result, alpha), 'different');
});

test('two suffixes that were one value in the base and two in the slice are different', () => {
  const result = compare(
    { requests: { [alpha]: [named('Line-Edit-cb60d0'), named('Line-Edit-cb60d0')] } },
    { requests: { [alpha]: [named('Line-Edit-7219a1'), named('Line-Edit-5c2e90')] } },
    { noiseRegister: registerOf([alpha, 'name-suffix']) },
  );

  assert.equal(outcomeOf(result, alpha), 'different');
});

test('the same suffix change without a register entry is different', () => {
  const result = compare(
    { requests: { [alpha]: [named('Line-Edit-cb60d0')] } },
    { requests: { [alpha]: [named('Line-Edit-7219a1')] } },
  );

  assert.equal(outcomeOf(result, alpha), 'different');
});

const first = request({ path: '/a' });
const second = request({ path: '/b' });
const poll = request({ method: 'GET', path: '/poll', body: undefined });
const orderAndPollCount = [
  { requests: { [alpha]: [first, second, poll] } },
  { requests: { [alpha]: [poll, second, first, poll] } },
];

test('order and poll-count differences in one test are register when the entry lists both classes', () => {
  const result = compare(...orderAndPollCount, { noiseRegister: registerOf([alpha, ['order', 'poll-count']]) });

  assert.equal(outcomeOf(result, alpha), 'register');
});

test('order and poll-count differences in one test are different when the entry lists only one of them', () => {
  for (const only of [['order'], ['poll-count']]) {
    const result = compare(...orderAndPollCount, { noiseRegister: registerOf([alpha, only]) });

    assert.equal(outcomeOf(result, alpha), 'different', `listing only ${only[0]}`);
  }
});

// The list is an addition, the single string stays valid.
test('a single string class keeps working beside the list form', () => {
  const result = compare(
    { requests: { [alpha]: [first, second] } },
    { requests: { [alpha]: [second, first] } },
    { noiseRegister: registerOf([alpha, 'order']) },
  );

  assert.equal(outcomeOf(result, alpha), 'register');
});

// Every poll creates a camera, so each poll text carries a new role number.
const numberedPolls = (count, { path: pollPath = '/cameras', prefix = 'cam' } = {}) => Array.from(
  { length: count },
  (_, index) => request({ method: 'POST', path: pollPath, body: { path: `${prefix}-<id#${11 + index}>` } }),
);

test('a poll-count test whose polls carry the next role number each time is register when only the number of polls differs', () => {
  const result = compare(
    { requests: { [alpha]: numberedPolls(3) } },
    { requests: { [alpha]: numberedPolls(5) } },
    { noiseRegister: registerOf([alpha, 'poll-count']) },
  );

  assert.equal(outcomeOf(result, alpha), 'register');
});

// The widening must not make the class a free pass.
test('numbered polls that differ in count are different without a register entry', () => {
  const result = compare(
    { requests: { [alpha]: numberedPolls(3) } },
    { requests: { [alpha]: numberedPolls(5) } },
  );

  assert.equal(outcomeOf(result, alpha), 'different');
});

test('a poll-count test whose non-poll request changed its path is different even when the polls are numbered', () => {
  const result = compare(
    { requests: { [alpha]: [first, ...numberedPolls(3)] } },
    { requests: { [alpha]: [request({ path: '/changed' }), ...numberedPolls(5)] } },
    { noiseRegister: registerOf([alpha, 'poll-count']) },
  );

  assert.equal(outcomeOf(result, alpha), 'different');
});

test('a poll-count test whose non-poll request changed its method is different even when the polls are numbered', () => {
  const result = compare(
    { requests: { [alpha]: [first, ...numberedPolls(3)] } },
    { requests: { [alpha]: [request({ path: '/a', method: 'PUT' }), ...numberedPolls(5)] } },
    { noiseRegister: registerOf([alpha, 'poll-count']) },
  );

  assert.equal(outcomeOf(result, alpha), 'different');
});

// Only the digits are ignored, not the text around them.
test('a poll-count test whose polls changed apart from their role numbers is different', () => {
  const result = compare(
    { requests: { [alpha]: numberedPolls(3) } },
    { requests: { [alpha]: numberedPolls(5, { prefix: 'dev' }) } },
    { noiseRegister: registerOf([alpha, 'poll-count']) },
  );

  assert.equal(outcomeOf(result, alpha), 'different');
});

// Random camera addresses collide, so the recorder numbers an octet role differently.
const addressed = (url, path = '/cameras') => request({ path, body: { name: 'Cam-<hex8#7>', rtspUrl: url } });
const differencesOf = (result, name) => result.tests.find((entry) => entry.test === name)?.differences ?? [];

test('requests that differ only in the number of an octet role are allowed and name the octet role, with no register entry', () => {
  const result = compare(
    { requests: { [alpha]: [addressed('rtsp://10.0.5.<octet#4>/h264')] } },
    { requests: { [alpha]: [addressed('rtsp://10.0.5.<octet#1>/h264')] } },
  );

  assert.equal(outcomeOf(result, alpha), 'allowed');
  assert.ok(differencesOf(result, alpha).some((difference) => difference.includes('octet')), differencesOf(result, alpha).join('\n'));
  assert.equal(result.exitCode, 0);
});

// Only the number of an octet role is relaxed.
test('a changed address prefix beside octet roles is different', () => {
  const result = compare(
    { requests: { [alpha]: [addressed('rtsp://10.0.5.<octet#1>/h264')] } },
    { requests: { [alpha]: [addressed('rtsp://10.0.6.<octet#1>/h264')] } },
  );

  assert.equal(outcomeOf(result, alpha), 'different');
});

test('a changed path after an octet role is different', () => {
  const result = compare(
    { requests: { [alpha]: [addressed('rtsp://10.0.5.<octet#1>/h264')] } },
    { requests: { [alpha]: [addressed('rtsp://10.0.5.<octet#1>/h265')] } },
  );

  assert.equal(outcomeOf(result, alpha), 'different');
});

test('one more camera request in the slice is different even when its octet is numbered', () => {
  const result = compare(
    { requests: { [alpha]: [addressed('rtsp://10.0.5.<octet#1>/h264')] } },
    { requests: { [alpha]: [addressed('rtsp://10.0.5.<octet#1>/h264'), addressed('rtsp://10.0.5.<octet#2>/h264')] } },
  );

  assert.equal(outcomeOf(result, alpha), 'different');
});

test('an id role renumbered in the same request as an octet role is different', () => {
  const result = compare(
    { requests: { [alpha]: [request({ body: { owner: '<id#1>', rtspUrl: 'rtsp://10.0.5.<octet#4>/h264' } })] } },
    { requests: { [alpha]: [request({ body: { owner: '<id#2>', rtspUrl: 'rtsp://10.0.5.<octet#1>/h264' } })] } },
  );

  assert.equal(outcomeOf(result, alpha), 'different');
});

// A revoke that retries on a documented 409 setup race.
const webhook = (method, path, headers = {}, query = '') => request({
  method,
  path,
  query,
  body: method === 'GET' || method === 'DELETE' ? undefined : { name: 'hook' },
  headers: { authorization: 'jwt:operator', ...headers },
});
const create = webhook('POST', '/webhook-integrations');
const rotateNew = webhook('POST', '/webhook-integrations/<id#1>/rotate', { 'if-none-match': '*' });
const listActive = webhook('GET', '/webhook-integrations', {}, 'includeRevoked=false');
const listFab = webhook('GET', '/webhook-integrations', {}, 'fabId=munich');
const revoke = (version) => webhook('DELETE', '/webhook-integrations/<id#1>', { 'if-match': `"${version}"` });
const rotateRevoked = webhook('POST', '/webhook-integrations/<id#1>/rotate', { 'if-match': '"1"' });
const retriedRevoke = [create, rotateNew, listActive, revoke(0), listActive, revoke(1), listFab, rotateRevoked];
const plainRevoke = [create, rotateNew, listActive, revoke(1), listFab, rotateRevoked];

test('a retried revoke is register when the entry lists if-match-value and poll-count', () => {
  const result = compare(
    { requests: { [alpha]: retriedRevoke } },
    { requests: { [alpha]: plainRevoke } },
    { noiseRegister: registerOf([alpha, ['if-match-value', 'poll-count']]) },
  );

  assert.equal(outcomeOf(result, alpha), 'register');
});

// The class is named per test and relaxes only the If-Match value.
test('a retried revoke registered as poll-count alone is different', () => {
  const result = compare(
    { requests: { [alpha]: retriedRevoke } },
    { requests: { [alpha]: plainRevoke } },
    { noiseRegister: registerOf([alpha, 'poll-count']) },
  );

  assert.equal(outcomeOf(result, alpha), 'different');
});

test('a retried revoke with no register entry is different', () => {
  const result = compare({ requests: { [alpha]: retriedRevoke } }, { requests: { [alpha]: plainRevoke } });

  assert.equal(outcomeOf(result, alpha), 'different');
});

test('an If-Match value change in a test without the class is different', () => {
  const result = compare(
    { requests: { [alpha]: [create, revoke(0)] } },
    { requests: { [alpha]: [create, revoke(1)] } },
    { noiseRegister: registerOf([beta, 'if-match-value']) },
  );

  assert.equal(outcomeOf(result, alpha), 'different');
});

test('an if-match-value test whose request changed its method is different', () => {
  const result = compare(
    { requests: { [alpha]: [create, revoke(0)] } },
    { requests: { [alpha]: [create, webhook('PUT', '/webhook-integrations/<id#1>', { 'if-match': '"1"' })] } },
    { noiseRegister: registerOf([alpha, 'if-match-value']) },
  );

  assert.equal(outcomeOf(result, alpha), 'different');
});

test('an if-match-value test whose request changed another header is different', () => {
  const result = compare(
    { requests: { [alpha]: [create, revoke(0)] } },
    { requests: { [alpha]: [create, webhook('DELETE', '/webhook-integrations/<id#1>', { 'if-match': '"1"', 'x-extra': 'on' })] } },
    { noiseRegister: registerOf([alpha, 'if-match-value']) },
  );

  assert.equal(outcomeOf(result, alpha), 'different');
});

// A name suffix and an octet collision varied in one test.
const layoutThenCamera = (name, url) => [named(name), named(name.toUpperCase()), addressed(url)];

test('a name-suffix test whose requests also differ in an octet number is register', () => {
  const result = compare(
    { requests: { [alpha]: layoutThenCamera('lay-case-d5d5f9f', 'rtsp://10.0.5.<octet#2>/h264') } },
    { requests: { [alpha]: layoutThenCamera('lay-case-1d2fa46', 'rtsp://10.0.5.<octet#1>/h264') } },
    { noiseRegister: registerOf([alpha, 'name-suffix']) },
  );

  assert.equal(outcomeOf(result, alpha), 'register');
});

test('the same suffix and octet change without a register entry is different', () => {
  const result = compare(
    { requests: { [alpha]: layoutThenCamera('lay-case-d5d5f9f', 'rtsp://10.0.5.<octet#2>/h264') } },
    { requests: { [alpha]: layoutThenCamera('lay-case-1d2fa46', 'rtsp://10.0.5.<octet#1>/h264') } },
  );

  assert.equal(outcomeOf(result, alpha), 'different');
});

test('a name-suffix test whose octet request also changed its address prefix is different', () => {
  const result = compare(
    { requests: { [alpha]: layoutThenCamera('lay-case-d5d5f9f', 'rtsp://10.0.5.<octet#2>/h264') } },
    { requests: { [alpha]: layoutThenCamera('lay-case-1d2fa46', 'rtsp://10.0.6.<octet#1>/h264') } },
    { noiseRegister: registerOf([alpha, 'name-suffix']) },
  );

  assert.equal(outcomeOf(result, alpha), 'different');
});

// The join runs over the tests of both trx files and both logs, not over the logs alone.
const newcomer = `${classPrefix}.Shard2.NewcomerTests.Does_newcomer`;
const entryOf = (result, name) => result.tests.find((entry) => entry.test === name);

test('a test that passed in the slice trx only is new, listed by name, and does not block', () => {
  const result = compare({}, { addTests: [newcomer] });

  assert.equal(outcomeOf(result, newcomer), 'new');
  assert.equal(result.counts.new, 1);
  assert.equal(result.exitCode, 0);
  assert.ok(summarise(result).includes(newcomer), 'the summary names the new test');
});

test('a test in the base trx only is different and says it was removed or renamed in the slice', () => {
  const result = compare({}, { omitFromTrx: [gamma], omitTest: [gamma] });

  assert.equal(outcomeOf(result, gamma), 'different');
  assert.match(entryOf(result, gamma).reason ?? '', /removed or renamed in the slice/);
  assert.equal(result.exitCode, 1);
});

test('a test that passed in both trx files and has no log lines in either is unlogged, listed by name, and does not block', () => {
  const result = compare({ omitTest: [gamma] }, { omitTest: [gamma] });

  assert.equal(outcomeOf(result, gamma), 'unlogged');
  assert.equal(result.counts.unlogged, 1);
  assert.equal(result.exitCode, 0);
  assert.ok(summarise(result).includes(gamma), 'the summary names the unlogged test');
});

test('the summary table has a row for the new and the unlogged outcomes', () => {
  const summary = summarise(compare({ omitTest: [gamma] }, { omitTest: [gamma], addTests: [newcomer] }));

  assert.match(summary, /\| new \| 1 \|/);
  assert.match(summary, /\| unlogged \| 1 \|/);
});

// A test that did not pass in both trx files stays incomplete.
test('a test in both trx files that failed in the slice stays incomplete and exits 2', () => {
  const result = compare({}, { failed: [alpha] });

  assert.equal(outcomeOf(result, alpha), 'incomplete');
  assert.equal(result.exitCode, 2);
});

// Only reads are collapsed: a write repeated N times was sent N times.
const post = (path) => request({ method: 'POST', path });

test('a POST sent three times in the base and once in the slice is different', () => {
  const result = compare(
    { requests: { [alpha]: [post('/layouts'), post('/layouts'), post('/layouts')] } },
    { requests: { [alpha]: [post('/layouts')] } },
  );

  assert.equal(outcomeOf(result, alpha), 'different');
  assert.equal(result.exitCode, 1);
});

for (const method of ['PUT', 'PATCH', 'DELETE']) {
  test(`a ${method} sent twice in the base and once in the slice is different`, () => {
    const write = request({ method, path: '/layouts/x', body: method === 'DELETE' ? undefined : { name: 'wall' } });

    const result = compare({ requests: { [alpha]: [write, write] } }, { requests: { [alpha]: [write] } });

    assert.equal(outcomeOf(result, alpha), 'different');
  });
}

test('a HEAD request repeated consecutively collapses like a GET', () => {
  const head = request({ method: 'HEAD', path: '/layouts/x', body: undefined });

  const result = compare({ requests: { [alpha]: [head] } }, { requests: { [alpha]: [head, head, head] } });

  assert.equal(outcomeOf(result, alpha), 'identical');
});

// Writes sent the same number of times stay identical.
test('a POST sent twice in both runs is identical', () => {
  const result = compare(
    { requests: { [alpha]: [post('/layouts'), post('/layouts')] } },
    { requests: { [alpha]: [post('/layouts'), post('/layouts')] } },
  );

  assert.equal(outcomeOf(result, alpha), 'identical');
});

// poll-count renumbers the roles of the collapsed sequence by first appearance instead of stripping them.
const getCamera = (role) => request({ method: 'GET', path: `/cameras/${role}`, body: undefined });
const createCamera = request({ method: 'POST', path: '/cameras', body: { name: 'cam', owner: '<id#1>' } });

test('a poll-count test whose poll names another role is different, because the numbers are no longer stripped', () => {
  const result = compare(
    { requests: { [alpha]: [createCamera, getCamera('<id#1>')] } },
    { requests: { [alpha]: [createCamera, getCamera('<id#2>')] } },
    { noiseRegister: registerOf([alpha, 'poll-count']) },
  );

  assert.equal(outcomeOf(result, alpha), 'different');
  assert.equal(result.exitCode, 1);
});

// Renumbering by first appearance still absorbs a shifted numbering.
test('a poll-count test whose roles are shifted by extra polls is register once the roles are renumbered', () => {
  const polled = (count, role) => [
    ...Array.from({ length: count }, (_, index) => request({ method: 'POST', path: '/cameras', body: { path: `cam-<id#${11 + index}>` } })),
    getCamera(role),
  ];

  const result = compare(
    { requests: { [alpha]: polled(2, '<id#12>') } },
    { requests: { [alpha]: polled(4, '<id#14>') } },
    { noiseRegister: registerOf([alpha, 'poll-count']) },
  );

  assert.equal(outcomeOf(result, alpha), 'register');
});

// The combinations keep working with the renumbering.
test('if-match-value and poll-count together keep a retried revoke register', () => {
  const result = compare(
    { requests: { [alpha]: retriedRevoke } },
    { requests: { [alpha]: plainRevoke } },
    { noiseRegister: registerOf([alpha, ['poll-count', 'if-match-value']]) },
  );

  assert.equal(outcomeOf(result, alpha), 'register');
});

// A wire file names a member inside an array as the C# pins do: `tiles[].overlayIdentifier`.
function wireDirectoryOf(wire) {
  const directory = freshDirectory();
  writeFileSync(path.join(directory, 'Tiles.wire.json'), JSON.stringify({ method: 'POST', path: '/layouts', ...wire }));
  return directory;
}

const tiled = (...tiles) => request({ body: { name: 'wall', tiles } });

function compareTiles(wire, baseTiles, sliceTiles) {
  return compare(
    { requests: { [alpha]: [tiled(...baseTiles)] } },
    { requests: { [alpha]: [tiled(...sliceTiles)] } },
    { wireDirectory: wireDirectoryOf(wire) },
  );
}

test('an absent member against null inside an array element is allowed when the wire file lists it with []', () => {
  const result = compareTiles(
    { absentEqualsNull: ['tiles[].overlayIdentifier'] },
    [{ camera: 'a' }, { camera: 'b' }],
    [{ camera: 'a', overlayIdentifier: null }, { camera: 'b' }],
  );

  assert.equal(outcomeOf(result, alpha), 'allowed');
  assert.equal(result.exitCode, 0);
});

test('the allowed difference inside an array element is named by its wire file path', () => {
  const result = compareTiles(
    { absentEqualsNull: ['tiles[].overlayIdentifier'] },
    [{ camera: 'a' }],
    [{ camera: 'a', overlayIdentifier: null }],
  );

  assert.deepEqual(differencesOf(result, alpha), ['POST /layouts: tiles[].overlayIdentifier: absent against null']);
});

test('members sent in another order inside a verbatim member of an array element are different', () => {
  const result = compareTiles(
    { verbatim: ['tiles[].payload'] },
    [{ camera: 'a', payload: { a: 1, b: 2 } }],
    [{ camera: 'a', payload: { b: 2, a: 1 } }],
  );

  assert.equal(outcomeOf(result, alpha), 'different');
});

test('members sent in another order inside a verbatim array element are different', () => {
  const result = compareTiles(
    { verbatim: ['tiles[]'] },
    [{ camera: 'a', column: 1 }],
    [{ column: 1, camera: 'a' }],
  );

  assert.equal(outcomeOf(result, alpha), 'different');
});

test('an absent member against null inside a verbatim array element is different even when the wire file lists the member', () => {
  const result = compareTiles(
    { verbatim: ['tiles[]'], absentEqualsNull: ['tiles[].overlayIdentifier'] },
    [{ camera: 'a' }],
    [{ camera: 'a', overlayIdentifier: null }],
  );

  assert.equal(outcomeOf(result, alpha), 'different');
});

test('a difference outside a verbatim array element is allowed and the element is not named', () => {
  const result = compareBodies(
    { verbatim: ['tiles[]'] },
    { name: 'wall', tiles: [{ camera: 'a', column: 1 }] },
    { tiles: [{ camera: 'a', column: 1 }], name: 'wall' },
  );

  assert.equal(outcomeOf(result, alpha), 'allowed');
  assert.deepEqual(differencesOf(result, alpha), ['POST /layouts: member order differs at body']);
});

test('members sent in another order in a body that is verbatim at its root are different', () => {
  const result = compareBodies({ verbatim: [''] }, { name: 'wall', columns: 3 }, { columns: 3, name: 'wall' });

  assert.equal(outcomeOf(result, alpha), 'different');
});

test('an absent member against null at a top-level member the wire file lists is allowed', () => {
  const result = compare(
    { requests: { [alpha]: [request({ body: { name: 'wall' } })] } },
    { requests: { [alpha]: [request({ body: { name: 'wall', grid: null } })] } },
    { wireDirectory: wireDirectoryOf({ absentEqualsNull: ['grid'] }) },
  );

  assert.equal(outcomeOf(result, alpha), 'allowed');
});

test('an absent member against null inside an array element the wire file does not list is different', () => {
  const result = compareTiles(
    { absentEqualsNull: ['tiles[].overlayIdentifier'] },
    [{ camera: 'a' }],
    [{ camera: 'a', note: null }],
  );

  assert.equal(outcomeOf(result, alpha), 'different');
});

// The dotted spelling a wire file used to need for an array member no longer applies.
test('an absent member against null inside an array element is different when the wire file lists it without []', () => {
  const result = compareTiles(
    { absentEqualsNull: ['tiles.overlayIdentifier'] },
    [{ camera: 'a' }],
    [{ camera: 'a', overlayIdentifier: null }],
  );

  assert.equal(outcomeOf(result, alpha), 'different');
});

function compareBodies(wire, baseBody, sliceBody) {
  return compare(
    { requests: { [alpha]: [request({ body: baseBody })] } },
    { requests: { [alpha]: [request({ body: sliceBody })] } },
    { wireDirectory: wireDirectoryOf(wire) },
  );
}

test('an absent member against null inside a nested array element is allowed when the wire file lists it with [][]', () => {
  const result = compareBodies(
    { absentEqualsNull: ['grid[][].a'] },
    { name: 'wall', grid: [[{ b: 1 }]] },
    { name: 'wall', grid: [[{ b: 1, a: null }]] },
  );

  assert.equal(outcomeOf(result, alpha), 'allowed');
});

test('an absent member against null inside a nested array element is different when the wire file lists it with one []', () => {
  const result = compareBodies(
    { absentEqualsNull: ['grid[].a'] },
    { name: 'wall', grid: [[{ b: 1 }]] },
    { name: 'wall', grid: [[{ b: 1, a: null }]] },
  );

  assert.equal(outcomeOf(result, alpha), 'different');
});

test('an absent member against null inside a root array element is allowed when the wire file lists it with a leading []', () => {
  const result = compareBodies({ absentEqualsNull: ['[].a'] }, [{ b: 1 }], [{ b: 1, a: null }]);

  assert.equal(outcomeOf(result, alpha), 'allowed');
});

test('an absent member against null inside a root array element is different when the wire file lists it without []', () => {
  const result = compareBodies({ absentEqualsNull: ['a'] }, [{ b: 1 }], [{ b: 1, a: null }]);

  assert.equal(outcomeOf(result, alpha), 'different');
});
