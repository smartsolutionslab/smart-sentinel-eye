// The e2e job keeps the last console lines of a resource that died during start, scrubbed, because
// this repository is public and the job log is readable by anyone.

import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { fileURLToPath } from 'node:url';
import path from 'node:path';
import test, { after } from 'node:test';

const script = path.join(path.dirname(fileURLToPath(import.meta.url)), 'dump-dead-resource-logs.mjs');

const jwt = 'eyJhbGciOiJSUzI1NiJ9.eyJzdWIiOiJ4eHh4eHh4eCJ9.c2lnbmF0dXJlLXZhbHVl';

const roots = [];
after(() => roots.forEach((root) => rmSync(root, { recursive: true, force: true })));

function fixture({ status, files }) {
  const root = mkdtempSync(path.join(tmpdir(), 'dead-resource-'));
  roots.push(root);
  const statusFile = path.join(root, 'stack-status.tsv');
  writeFileSync(statusFile, `# stack-status v1\n${status.map((line) => line.join('\t')).join('\n')}\n`);
  const dcp = path.join(root, 'aspire-dcp123');
  mkdirSync(dcp);
  for (const [name, content] of Object.entries(files)) writeFileSync(path.join(dcp, name), content);
  return { statusFile, root };
}

function run({ statusFile, root }, extra = []) {
  const result = spawnSync(
    process.execPath,
    [script, '--status', statusFile, '--dcp-root', root, '--lines', '5', ...extra],
    { encoding: 'utf8' },
  );
  assert.doesNotMatch(result.stderr, /Cannot find module/, 'the script must exist');
  return result;
}

const lines = (count, tail = []) =>
  [...Array.from({ length: count }, (_, index) => `line ${index + 1}`), ...tail].join('\n');

test('A_dead_resources_last_lines_are_printed_and_the_earlier_ones_are_not', () => {
  const result = run(
    fixture({
      status: [
        ['kiosk-web', 'Finished', '1'],
        ['gateway', 'Running', ''],
      ],
      files: { 'kiosk-web-abc_out_1': lines(50), 'gateway-xyz_out_2': 'gateway chatter' },
    }),
  );
  assert.equal(result.status, 0);
  assert.match(result.stdout, /kiosk-web/);
  assert.match(result.stdout, /line 50/);
  assert.doesNotMatch(result.stdout, /line 10\b/);
  assert.doesNotMatch(result.stdout, /gateway chatter/);
});

test('Credentials_in_the_output_never_reach_the_log', () => {
  const result = run(
    fixture({
      status: [['kiosk-web', 'Finished', '1']],
      files: {
        'kiosk-web-abc_out_1': lines(2, [
          `token ${jwt}`,
          'client_secret=hunter2hunter2',
          'Authorization: Bearer abcdefghijklmnopqrstuvwxyz0123',
        ]),
      },
    }),
  );
  assert.doesNotMatch(result.stdout, /eyJhbGci|hunter2|abcdefghijklmnopqrstuvwxyz0123/);
  assert.match(result.stdout, /\[REDACTED/);
});

test('Connection_string_and_url_credentials_never_reach_the_log', () => {
  const result = run(
    fixture({
      status: [['migrations', 'Finished', '1']],
      files: {
        'migrations-abc_out_1': lines(0, [
          'Host=db;Username=postgres;Password=Sekret-One;Database=x',
          'AccountName=dev;AccountKey=U2VrZXQtVHdv==;Blob=x',
          'amqp://guest:Sekret-Three@rabbit:5672',
          'KC_BOOTSTRAP_ADMIN_PASSWORD: Sekret-Four',
        ]),
      },
    }),
  );
  assert.doesNotMatch(result.stdout, /Sekret|U2VrZXQ/);
  assert.match(result.stdout, /Host=db/);
  assert.match(result.stdout, /@rabbit:5672/);
});

test('A_dead_resource_with_no_output_file_says_so', () => {
  const result = run(fixture({ status: [['kiosk-web', 'FailedToStart', '']], files: {} }));
  assert.equal(result.status, 0);
  assert.match(result.stdout, /kiosk-web.*no console output/i);
});

test('A_stack_where_everything_started_prints_nothing_about_resources', () => {
  const result = run(
    fixture({
      status: [
        ['gateway', 'Running', ''],
        ['migrations', 'Finished', '0'],
      ],
      files: { 'gateway-x_out_1': 'chatter' },
    }),
  );
  assert.equal(result.status, 0);
  assert.doesNotMatch(result.stdout, /chatter/);
});

test('A_missing_status_report_does_not_fail_the_step_that_prints_evidence', () => {
  const result = run({ statusFile: path.join(tmpdir(), 'no-such-status.tsv'), root: tmpdir() });
  assert.equal(result.status, 0);
});

test('The_AppHost_log_tail_is_scrubbed_too', () => {
  const stack = fixture({ status: [['gateway', 'Running', '']], files: {} });
  const log = path.join(stack.root, 'apphost.log');
  writeFileSync(log, lines(50, [`password=hunter2hunter2 ${jwt}`]));
  const result = run(stack, ['--apphost-log', log]);
  assert.match(result.stdout, /apphost\.log/);
  assert.doesNotMatch(result.stdout, /hunter2|eyJhbGci/);
  assert.doesNotMatch(result.stdout, /line 10\b/);
});
