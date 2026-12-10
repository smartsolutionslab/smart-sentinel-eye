// Guard for the shape of .github/workflows/ci.yml: least-privilege token, one nightly
// schedule, an unfiltered pull_request trigger, and a concurrency group that keeps the
// nightly run from being cancelled by a push.
//
// ci.yml is read as text, in the style of classify-ci-diff.test.mjs, with no YAML
// dependency. Each check is a function over the workflow text, so it can be run against
// the real file and against a known-good fixture mutated to break exactly that check.

import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import path from 'node:path';
import test from 'node:test';

const repositoryRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const workflow = readFileSync(path.join(repositoryRoot, '.github', 'workflows', 'ci.yml'), 'utf8');

// The text of a top-level key's block, up to the next top-level key.
const topLevelBlock = (text, key) => new RegExp(`^${key}:[^\\n]*\\n(?:(?: .*| *#.*| *)\\n)*`, 'm').exec(text)?.[0];

// The text of a key one level down (two spaces) inside the `on:` block.
const triggerBlock = (text, trigger) => {
  const on = topLevelBlock(text, 'on') ?? '';
  return new RegExp(`^ {2}${trigger}:[^\\n]*\\n(?: {3,}.*\\n|\\s*#.*\\n)*`, 'm').exec(on)?.[0];
};

const contentLines = (block) =>
  (block ?? '')
    .split('\n')
    .map((line) => line.replace(/#.*$/, '').trimEnd())
    .filter((line) => line.trim());

const checks = {
  topLevelPermissionsAreContentsRead(text) {
    const lines = contentLines(topLevelBlock(text, 'permissions')).map((line) => line.trim());
    return lines.length === 2 && lines[0] === 'permissions:' && lines[1] === 'contents: read'
      ? []
      : [`top-level permissions must be exactly "contents: read", got: ${JSON.stringify(lines)}`];
  },

  noWritePermissionExceptActionsWrite(text) {
    return contentLines(text)
      .map((line) => line.trim())
      .filter((line) => /^permissions:\s*write-all\s*$/.test(line) || (/^[a-z-]+:\s*write\s*$/.test(line) && line !== 'actions: write'))
      .map((line) => `forbidden write permission: ${line}`);
  },

  everyCheckoutDoesNotPersistCredentials(text) {
    const steps = text.split(/^ {6}- /m).slice(1);
    return steps
      .filter((step) => /^uses: actions\/checkout@/.test(step))
      .filter((step) => !/^ {10}persist-credentials: false\s*$/m.test(step))
      .map((step) => `checkout without persist-credentials: false: ${step.split('\n')[0]}`);
  },

  exactlyOneScheduleCron(text) {
    const crons = contentLines(triggerBlock(text, 'schedule')).filter((line) => /^\s*- cron:/.test(line));
    return crons.length === 1 ? [] : [`expected exactly one schedule cron, got ${crons.length}`];
  },

  workflowDispatchIsPresent(text) {
    return triggerBlock(text, 'workflow_dispatch') ? [] : ['on: must contain workflow_dispatch'];
  },

  pullRequestHasNoBranchOrPathFilter(text) {
    const block = triggerBlock(text, 'pull_request');
    if (!block) return ['on: must contain pull_request'];
    return contentLines(block)
      .filter((line) => /^\s+(branches|branches-ignore|paths|paths-ignore):/.test(line))
      .map((line) => `pull_request must not filter: ${line.trim()}`);
  },

  concurrencyGroupSeparatesScheduleRuns(text) {
    const group = /^ {2}group:(.*)$/m.exec(topLevelBlock(text, 'concurrency') ?? '')?.[1] ?? '';
    return /github\.event_name == 'schedule'/.test(group) ? [] : [`concurrency group must separate schedule runs, got: ${group.trim()}`];
  },
};

const knownGood = `name: CI

on:
  pull_request:
  push:
    branches: [develop, main]
  schedule:
    - cron: '17 2 * * *'
  workflow_dispatch:

permissions:
  contents: read

concurrency:
  group: ci-\${{ github.workflow }}-\${{ github.event_name == 'schedule' && 'nightly' || github.ref }}
  cancel-in-progress: true

jobs:
  changes:
    runs-on: ubuntu-latest
    steps:
      - uses: actions/checkout@abc # v4
        with:
          fetch-depth: 0
          persist-credentials: false
  cancel:
    runs-on: ubuntu-latest
    permissions:
      actions: write
    steps:
      - uses: actions/checkout@abc # v4
        with:
          persist-credentials: false
`;

// Each mutation breaks exactly one check in the known-good fixture.
const mutations = {
  topLevelPermissionsAreContentsRead: (text) => text.replace('permissions:\n  contents: read', 'permissions:\n  contents: write'),
  noWritePermissionExceptActionsWrite: (text) => text.replace('actions: write', 'pull-requests: write'),
  everyCheckoutDoesNotPersistCredentials: (text) => text.replace('          fetch-depth: 0\n          persist-credentials: false\n', '          fetch-depth: 0\n'),
  exactlyOneScheduleCron: (text) => text.replace("    - cron: '17 2 * * *'\n", "    - cron: '17 2 * * *'\n    - cron: '0 * * * *'\n"),
  workflowDispatchIsPresent: (text) => text.replace('  workflow_dispatch:\n', ''),
  pullRequestHasNoBranchOrPathFilter: (text) => text.replace('  pull_request:\n', '  pull_request:\n    branches: [develop]\n'),
  concurrencyGroupSeparatesScheduleRuns: (text) => text.replace("github.event_name == 'schedule' && 'nightly' || ", ''),
};

test('the_known_good_fixture_passes_every_check', () => {
  for (const [name, check] of Object.entries(checks)) {
    assert.deepEqual(check(knownGood), [], `${name} must pass on the known-good fixture`);
  }
});

for (const name of Object.keys(checks)) {
  test(`${name}_fails_on_a_mutated_copy`, () => {
    const mutated = mutations[name](knownGood);
    assert.notEqual(mutated, knownGood, `the ${name} mutation must change the fixture`);
    assert.notDeepEqual(checks[name](mutated), [], `${name} must fail on its mutation`);
  });

  test(`ci_yml_satisfies_${name}`, () => {
    assert.deepEqual(checks[name](workflow), []);
  });
}
