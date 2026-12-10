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

// The e2e shard wiring: the run step asks for its planned list, and the plan is checked against
// Playwright before the stack boots, because Playwright drops an unknown list entry silently.

const jobBlock = (text, job) => {
  const start = new RegExp(`^ {2}${job}:\\s*$`, 'm').exec(text);
  if (!start) return '';
  const rest = text.slice(start.index + start[0].length);
  const next = /^ {2}[A-Za-z0-9_-]+:\s*$/m.exec(rest);
  return next ? rest.slice(0, next.index) : rest;
};

const stepsOf = (text, job) =>
  jobBlock(text, job)
    .split(/^ {6}- /m)
    .slice(1)
    .map((step) => ({
      text: step,
      name: /^name: (.*)$/m.exec(step)?.[1].trim(),
      run: contentLines(/^ {8}run:(?: *\|)?[^\n]*\n?((?: {10,}.*\n?)*)/m.exec(step)?.[0] ?? '').join('\n'),
    }));

const stepIndex = (steps, name) => steps.findIndex((step) => step.name === name);
const planScript = 'node scripts/e2e-shard-plan.mjs';
const planStepIndex = (steps) =>
  steps.findIndex((step) => step.run.includes(planScript) && !/e2e-shard-plan\.mjs (check|verify)/.test(step.run));

const e2eChecks = {
  theRunStepReadsItsTestListWithoutADoubleDash(text) {
    const run = stepsOf(text, 'e2e-shards').find((step) => step.name === 'Run the Playwright e2e suite')?.run ?? '';
    if (!/pnpm test:e2e --test-list "[^"]+"/.test(run)) return [`run step must run pnpm test:e2e --test-list "...", got: ${run.trim()}`];
    return / -- /.test(run) ? [`run step has a standalone " -- ": ${run.trim()}`] : [];
  },

  aPlanStepForTheMatrixShardPrecedesTheRunStep(text) {
    const steps = stepsOf(text, 'e2e-shards');
    const plan = planStepIndex(steps);
    const run = stepIndex(steps, 'Run the Playwright e2e suite');
    if (plan === -1 || !steps[plan].run.includes('matrix.shard')) return ['a step must run the shard plan for matrix.shard'];
    return plan < run ? [] : ['the plan step must come before the run step'];
  },

  theShardListCheckIsRequiredAndRunsBeforeTheBoot(text) {
    const steps = stepsOf(text, 'e2e-shards');
    const check = stepIndex(steps, 'Check the shard list against Playwright');
    if (check === -1) return ['step "Check the shard list against Playwright" is missing'];
    const problems = [];
    if (!steps[check].run.includes(`${planScript} check`)) problems.push(`the check step must run "${planScript} check"`);
    if (!(planStepIndex(steps) !== -1 && planStepIndex(steps) < check)) problems.push('the check step must come after the plan step');
    const boot = stepIndex(steps, 'Boot the Aspire stack (run mode) in the background');
    if (!(boot !== -1 && check < boot)) problems.push('the check step must come before the stack boots');
    if (/^ {8}if:/m.test(steps[check].text)) problems.push('the check step must carry no if:');
    if (/^ {8}continue-on-error:/m.test(steps[check].text)) problems.push('the check step must carry no continue-on-error');
    return problems;
  },

  theShardCoverageJobVerifiesThePlan(text) {
    return stepsOf(text, 'e2e-shard-coverage').some((step) => step.run.includes(`${planScript} verify`))
      ? []
      : [`e2e-shard-coverage must run "${planScript} verify"`];
  },
};

const e2eKnownGood = `jobs:
  e2e-shards:
    steps:
      - name: Plan this shard
        run: node scripts/e2e-shard-plan.mjs "\${{ matrix.shard }}" > "$RUNNER_TEMP/shard.list"

      - name: Check the shard list against Playwright
        run: node scripts/e2e-shard-plan.mjs check "$RUNNER_TEMP/shard.list"

      - name: Boot the Aspire stack (run mode) in the background
        run: aspire run &

      - name: Run the Playwright e2e suite
        run: pnpm test:e2e --test-list "$RUNNER_TEMP/shard.list"
  e2e-shard-coverage:
    steps:
      - name: Verify the shards partition the suite
        run: node scripts/e2e-shard-plan.mjs verify
`;

const e2eMutations = {
  theRunStepReadsItsTestListWithoutADoubleDash: (text) => text.replace('pnpm test:e2e --test-list', 'pnpm test:e2e -- --test-list'),
  aPlanStepForTheMatrixShardPrecedesTheRunStep: (text) => text.replace('"${{ matrix.shard }}"', '1'),
  theShardListCheckIsRequiredAndRunsBeforeTheBoot: (text) =>
    text.replace('      - name: Check the shard list against Playwright\n', '      - name: Check the shard list against Playwright\n        continue-on-error: true\n'),
  theShardCoverageJobVerifiesThePlan: (text) => text.replace(`${planScript} verify`, 'echo skipped'),
};

// The check step also has to be first-class in ordering, not only in flags.
const checkAfterBoot = (text) => {
  const check = '      - name: Check the shard list against Playwright\n        run: node scripts/e2e-shard-plan.mjs check "$RUNNER_TEMP/shard.list"\n\n';
  return text.replace(check, '').replace('      - name: Run the Playwright e2e suite', `${check}      - name: Run the Playwright e2e suite`);
};

test('the_e2e_known_good_fixture_passes_every_check', () => {
  for (const [name, check] of Object.entries(e2eChecks)) {
    assert.deepEqual(check(e2eKnownGood), [], `${name} must pass on the known-good fixture`);
  }
});

test('the_shard_list_check_fails_when_it_comes_after_the_boot', () => {
  const mutated = checkAfterBoot(e2eKnownGood);
  assert.notEqual(mutated, e2eKnownGood);
  assert.notDeepEqual(e2eChecks.theShardListCheckIsRequiredAndRunsBeforeTheBoot(mutated), []);
});

for (const name of Object.keys(e2eChecks)) {
  test(`${name}_fails_on_a_mutated_copy`, () => {
    const mutated = e2eMutations[name](e2eKnownGood);
    assert.notEqual(mutated, e2eKnownGood, `the ${name} mutation must change the fixture`);
    assert.notDeepEqual(e2eChecks[name](mutated), [], `${name} must fail on its mutation`);
  });

  test(`ci_yml_satisfies_${name}`, () => {
    assert.deepEqual(e2eChecks[name](workflow), []);
  });
}
