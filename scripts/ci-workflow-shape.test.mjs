// Guard for the shape of .github/workflows/ci.yml: least-privilege token, one nightly
// schedule, an unfiltered pull_request trigger, and a concurrency group that keeps the
// nightly run from being cancelled by a push.
//
// ci.yml is read as text, with no YAML
// dependency. Each check is a function over the workflow text, so it can be run against
// the real file and against a known-good fixture mutated to break exactly that check.

import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { chmodSync, existsSync, mkdirSync, mkdtempSync, readFileSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { fileURLToPath } from 'node:url';
import path from 'node:path';
import test from 'node:test';
import { decide } from './ci-verdict.mjs';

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

// The verdict and the job graph: every test job needs only `changes`, cancels a failing PR run from
// its last step, and one `verdict` job (always run, never skipped) is the run's single result.

const testJobs = ['backend', 'frontend', 'integration-shards', 'integration-shard-coverage', 'e2e-shards', 'e2e-shard-coverage'];
const jobField = (text, job, key) => new RegExp(`^ {4}${key}:(.*)$`, 'm').exec(jobBlock(text, job))?.[1].trim() ?? '';
const needsOf = (text, job) =>
  (/^\[(.*)\]$/.exec(jobField(text, job, 'needs'))?.[1] ?? '')
    .split(',')
    .map((name) => name.trim())
    .filter(Boolean)
    .sort();
const sameSet = (actual, expected) => JSON.stringify(actual) === JSON.stringify([...expected].sort());
const jobKeys = (text) => [...text.slice(text.search(/^jobs:/m)).matchAll(/^ {2}([A-Za-z0-9_-]+):\s*$/gm)].map((match) => match[1]);
const tokenPattern = /GH_TOKEN|github\.token|secrets\.GITHUB_TOKEN/;

// The permissions a job really runs with: its own block, otherwise the workflow's.
const effectivePermissions = (text, job) => {
  const block = jobBlock(text, job);
  if (/^ {4}permissions:[ \t]*[^\s#]/m.test(block)) return ['<inline permissions>'];
  const own = /^ {4}permissions:\s*\n((?: {6}.*\n)+)/m.exec(block)?.[1];
  const lines = own ? own.split('\n') : contentLines(topLevelBlock(text, 'permissions')).slice(1);
  return lines.map((line) => line.replace(/#.*$/, '').trim()).filter(Boolean).sort();
};

const graphChecks = {
  theShardJobsNeedOnlyChanges(text) {
    return ['integration-shards', 'integration-shard-coverage', 'e2e-shards', 'e2e-shard-coverage']
      .filter((job) => !sameSet(needsOf(text, job), ['changes']))
      .map((job) => `${job} must have needs: [changes] and nothing else, got [${needsOf(text, job)}]`);
  },

  noIntegrationOrE2eAggregateJob(text) {
    return jobKeys(text)
      .filter((job) => job === 'integration' || job === 'e2e')
      .map((job) => `job ${job} must not exist`);
  },

  theVerdictJobIsNamedAndAlwaysRuns(text) {
    const problems = [];
    if (!jobBlock(text, 'verdict')) return ['job verdict is missing'];
    if (jobField(text, 'verdict', 'name') !== 'verdict') problems.push(`verdict must have name: verdict, got: ${jobField(text, 'verdict', 'name')}`);
    if (jobField(text, 'verdict', 'if') !== 'always()') problems.push(`verdict if: must be exactly always(), got: ${jobField(text, 'verdict', 'if')}`);
    return problems;
  },

  theVerdictNeedsChangesAndTheSixTestJobsOnly(text) {
    return sameSet(needsOf(text, 'verdict'), ['changes', ...testJobs])
      ? []
      : [`verdict must need changes plus the six test jobs and not render-leg-gate, got [${needsOf(text, 'verdict')}]`];
  },

  theVerdictReadsEveryNeedThroughTheScript(text) {
    const block = jobBlock(text, 'verdict');
    const problems = [];
    if (!/^ {10}NEEDS_JSON: \$\{\{ toJSON\(needs\) \}\} *$/m.test(block)) problems.push('verdict must receive toJSON(needs) as NEEDS_JSON through env:');
    if (!stepsOf(text, 'verdict').some((step) => step.run.includes('node scripts/ci-verdict.mjs'))) problems.push('verdict must run node scripts/ci-verdict.mjs');
    // A self-cancelled need reports `cancelled`, not `failure`: the verdict must not filter results itself.
    if (/\.result\b|contains\(needs/.test(stepsOf(text, 'verdict').map((step) => step.run).join('\n'))) problems.push('verdict must not read needs results inline');
    return problems;
  },

  theTestJobsHoldContentsReadOnly(text) {
    return testJobs
      .filter((job) => !sameSet(effectivePermissions(text, job), ['contents: read']))
      .map((job) => `${job} must hold exactly contents: read, got [${effectivePermissions(text, job)}]`);
  },

  theTokenAppearsOnlyInTheCancelJobsAndTheVerdictLookups(text) {
    const tokenLines = (value) => contentLines(value).filter((line) => tokenPattern.test(line)).length;
    return jobKeys(text).flatMap((job) => {
      const steps = stepsOf(text, job);
      const problems = steps.filter((step) => tokenPattern.test(step.run)).map(() => `${job}: the token must not appear in a run body`);
      if (job.startsWith('cancel-')) return problems;
      const inSteps = steps.reduce((sum, step) => sum + tokenLines(step.text), 0);
      if (tokenLines(jobBlock(text, job)) !== inSteps) problems.push(`${job}: the token appears outside a step env`);
      const allowed = (step) => job === 'verdict' && (/^ {8}id: failed *$/m.test(step.text) || step.run.includes('scripts/ci-commit-range.mjs'));
      return problems.concat(steps.filter((step) => tokenPattern.test(step.text) && !allowed(step)).map(() => `${job}: the token may appear only in a cancel job, the verdict's failed step and its commit-range step`));
    });
  },

  theRenderLegGateIsReportOnlyAndRunsWithTheE2eShards(text) {
    const problems = [];
    if (jobField(text, 'render-leg-gate', 'needs') !== '[e2e-shards, changes]') problems.push(`render-leg-gate needs must be [e2e-shards, changes], got: ${jobField(text, 'render-leg-gate', 'needs')}`);
    const condition = "always() && needs.changes.outputs.e2e == 'true'";
    if (jobField(text, 'render-leg-gate', 'if') !== condition) problems.push(`render-leg-gate if: must be ${condition}, got: ${jobField(text, 'render-leg-gate', 'if')}`);
    return problems;
  },

  noRunBodyInterpolatesNeedsEventOrStepsContext(text) {
    return jobKeys(text).flatMap((job) =>
      stepsOf(text, job)
        .filter((step) => /\$\{\{\s*(needs|github\.event|steps)\./.test(step.run))
        .map((step) => `${job}: a run body interpolates untrusted context: ${step.run.trim().slice(0, 80)}`),
    );
  },
};

const graphStep = (job) => `  ${job}:
    needs: [changes]
    if: needs.changes.outputs.e2e == 'true'
    permissions:
      contents: read
    steps:
      - name: Work
        run: echo work
`;

const graphKnownGood = `jobs:
  changes:
    runs-on: ubuntu-latest
    steps:
      - name: Classify
        run: echo changes
${testJobs.map((job) => graphStep(job)).join('')}  render-leg-gate:
    needs: [e2e-shards, changes]
    if: always() && needs.changes.outputs.e2e == 'true'
    steps:
      - name: Report
        run: echo report
  verdict:
    name: verdict
    needs: [changes, ${testJobs.join(', ')}]
    if: always()
    steps:
      - name: Decide
        env:
          NEEDS_JSON: \${{ toJSON(needs) }}
        run: node scripts/ci-verdict.mjs
`;

const graphMutations = {
  theShardJobsNeedOnlyChanges: (text) => text.replace('  e2e-shards:\n    needs: [changes]', '  e2e-shards:\n    needs: [backend, changes]'),
  noIntegrationOrE2eAggregateJob: (text) => `${text}  e2e:\n    needs: [e2e-shards]\n    steps:\n      - run: echo aggregate\n`,
  theVerdictJobIsNamedAndAlwaysRuns: (text) => text.replace('    if: always()\n    steps:\n      - name: Decide', "    if: always() && needs.changes.result == 'success'\n    steps:\n      - name: Decide"),
  theVerdictNeedsChangesAndTheSixTestJobsOnly: (text) => text.replace('needs: [changes, backend,', 'needs: [changes, render-leg-gate, backend,'),
  theVerdictReadsEveryNeedThroughTheScript: (text) => text.replace('run: node scripts/ci-verdict.mjs', "run: test \"${{ needs.backend.result }}\" != failure\n        # .result"),
  theTestJobsHoldContentsReadOnly: (text) => text.replace('      contents: read\n    steps:\n      - name: Work', '      contents: read\n      actions: write\n    steps:\n      - name: Work'),
  theTokenAppearsOnlyInTheCancelJobsAndTheVerdictLookups: (text) => text.replace('        run: echo work', '        env:\n          GH_TOKEN: ${{ github.token }}\n        run: echo work'),
  theRenderLegGateIsReportOnlyAndRunsWithTheE2eShards: (text) => text.replace('needs: [e2e-shards, changes]', 'needs: [e2e-shards]'),
  noRunBodyInterpolatesNeedsEventOrStepsContext: (text) => text.replace('run: echo report', 'run: echo "${{ github.event.pull_request.title }}"'),
};

test('the_graph_known_good_fixture_passes_every_check', () => {
  for (const [name, check] of Object.entries(graphChecks)) {
    assert.deepEqual(check(graphKnownGood), [], `${name} must pass on the known-good fixture`);
  }
});

for (const name of Object.keys(graphChecks)) {
  test(`${name}_fails_on_a_mutated_copy`, () => {
    const mutated = graphMutations[name](graphKnownGood);
    assert.notEqual(mutated, graphKnownGood, `the ${name} mutation must change the fixture`);
    assert.notDeepEqual(graphChecks[name](mutated), [], `${name} must fail on its mutation`);
  });

  test(`ci_yml_satisfies_${name}`, () => {
    assert.deepEqual(graphChecks[name](workflow), []);
  });
}

// Phase 6 findings. The verdict covers
// every job in the workflow (IR-2); a self-cancelling job says so before it cancels (IR-3); and a push or
// schedule verdict reports its commit range without being able to change the conclusion (IR-4).

const isolatedJobs = new Set(['changes', 'verdict', 'render-leg-gate']);
const isIsolated = (job) => isolatedJobs.has(job) || job.startsWith('cancel-');

const phase6Checks = {
  theVerdictNeedsEveryJobExceptTheIsolatedOnes(text) {
    const expected = jobKeys(text).filter((job) => !isIsolated(job));
    const actual = needsOf(text, 'verdict').filter((job) => job !== 'changes');
    return sameSet(actual, expected)
      ? []
      : [`verdict needs [${actual}] but the jobs besides changes, verdict and render-leg-gate are [${[...expected].sort()}]`];
  },

  theVerdictIsToldWhichJobsFailed(text) {
    const decide = stepsOf(text, 'verdict').find((step) => step.run.includes('node scripts/ci-verdict.mjs'));
    return /^ {10}FAILED_JOBS:/m.test(decide?.text ?? '') ? [] : ['the Decide step must receive FAILED_JOBS through env:'];
  },

  theCommitRangeLookupIsBestEffortAndOnlyOnPushAndSchedule(text) {
    const step = stepsOf(text, 'verdict').find((candidate) => candidate.run.includes('scripts/ci-commit-range.mjs'));
    if (!step) return ['the verdict job must run node scripts/ci-commit-range.mjs'];
    const problems = [];
    const condition = /^ {8}if: (.*)$/m.exec(step.text)?.[1] ?? '';
    if (!/github\.event_name != 'pull_request'|('push'.*'schedule'|'schedule'.*'push')/.test(condition)) problems.push(`the lookup must be limited to push and schedule runs, got if: ${condition}`);
    if (!/^ {8}continue-on-error: true *$/m.test(step.text)) problems.push('the lookup must be continue-on-error: true, so it cannot change the conclusion');
    if (!/^ {10}GH_TOKEN: .*github\.token/m.test(step.text)) problems.push('the lookup must take GH_TOKEN: ${{ github.token }} through env:');
    if (!/^ {10}HEAD_SHA:/m.test(step.text)) problems.push('the lookup must take HEAD_SHA through env:');
    return problems;
  },
};

const phase6KnownGood = graphKnownGood.replace(
    '        env:\n          NEEDS_JSON: ${{ toJSON(needs) }}\n        run: node scripts/ci-verdict.mjs\n',
    `      - name: Commit range
        if: github.event_name != 'pull_request'
        continue-on-error: true
        env:
          GH_TOKEN: \${{ github.token }}
          HEAD_SHA: \${{ github.sha }}
        run: node scripts/ci-commit-range.mjs
      - name: Decide
        env:
          NEEDS_JSON: \${{ toJSON(needs) }}
          FAILED_JOBS: \${{ steps.failed.outputs.jobs }}
        run: node scripts/ci-verdict.mjs
`,
  );

const phase6Mutations = {
  theVerdictNeedsEveryJobExceptTheIsolatedOnes: (text) => `${text}  a-job-added-later:\n    needs: [changes]\n    steps:\n      - run: echo new\n`,
  theVerdictIsToldWhichJobsFailed: (text) => text.replace('          FAILED_JOBS: ${{ steps.failed.outputs.jobs }}\n', ''),
  theCommitRangeLookupIsBestEffortAndOnlyOnPushAndSchedule: (text) => text.replace('        continue-on-error: true\n', ''),
};

test('the_phase_6_known_good_fixture_passes_every_check', () => {
  for (const [name, check] of Object.entries(phase6Checks)) {
    assert.deepEqual(check(phase6KnownGood), [], `${name} must pass on the known-good fixture`);
  }
});

for (const name of Object.keys(phase6Checks)) {
  test(`${name}_fails_on_a_mutated_copy`, () => {
    const mutated = phase6Mutations[name](phase6KnownGood);
    assert.notEqual(mutated, phase6KnownGood, `the ${name} mutation must change the fixture`);
    assert.notDeepEqual(phase6Checks[name](mutated), [], `${name} must fail on its mutation`);
  });

  test(`ci_yml_satisfies_${name}`, () => {
    assert.deepEqual(phase6Checks[name](workflow), []);
  });
}

// Phase 6 guards. A run body may interpolate only a context a pull request cannot write: the matrix,
// the runner and hashFiles. The earlier check bans three named contexts; this one is an allowlist, so
// github.head_ref, the usual way a branch name is injected into a shell, fails too. And the verdict's
// name-to-key map must cover every gated job, because renaming a job's name: would drop it from
// FAILED_JOBS without any other check noticing.

const allowedRunInterpolation = /^(matrix\.[A-Za-z0-9_-]+|runner\.[A-Za-z0-9_]+|hashFiles\('[^']*'(?:, *'[^']*')*\))$/;

const failedStepMap = (text) => {
  const run = stepsOf(text, 'verdict').find((step) => /startswith\("/.test(step.run))?.run ?? '';
  return [...run.matchAll(/startswith\("([^"]+)"\)\s*then\s*"([^"]+)"/g)].map((match) => ({ prefix: match[1], key: match[2] }));
};

const guardChecks = {
  everyRunBodyInterpolatesOnlyAllowedContexts(text) {
    return jobKeys(text).flatMap((job) =>
      stepsOf(text, job).flatMap((step) =>
        [...step.run.matchAll(/\$\{\{([^}]*)\}\}/g)]
          .map((match) => match[1].trim())
          .filter((expression) => !allowedRunInterpolation.test(expression))
          .map((expression) => `${job}: a run body interpolates \${{ ${expression} }}, which is not matrix, runner or hashFiles`),
      ),
    );
  },

  theFailedJobMapCoversEveryGatedJob(text) {
    const map = failedStepMap(text);
    if (map.length === 0) return ['the verdict job has no startswith("...") then "..." map in its failed step'];
    const keys = new Set(jobKeys(text));
    const problems = map.filter(({ key }) => !keys.has(key)).map(({ key }) => `the failed step maps to ${key}, which is not a job`);
    for (const job of needsOf(text, 'verdict').filter((need) => need !== 'changes')) {
      const name = jobField(text, job, 'name');
      const mapped = map.filter(({ key }) => key === job);
      if (mapped.length === 0) problems.push(`${job}: the failed step has no prefix for it`);
      else if (!mapped.some(({ prefix }) => name.startsWith(prefix))) problems.push(`${job}: name "${name}" does not start with its failed-step prefix ${mapped.map(({ prefix }) => `"${prefix}"`).join(', ')}`);
    }
    return problems;
  },
};

const guardKnownGood = `jobs:
  backend:
    name: backend — build
    steps:
      - name: Shard
        run: echo "\${{ matrix.shard }} \${{ runner.temp }} \${{ hashFiles('a/**', 'b') }}"
  frontend:
    name: frontend — lint
    steps:
      - run: echo ok
  verdict:
    name: verdict
    needs: [changes, backend, frontend]
    steps:
      - name: Find the jobs that failed a step
        run: |
          jobs="$(gh api x --jq '
            .jobs[] | .name
            | if startswith("backend") then "backend"
              elif startswith("frontend") then "frontend"
              else empty end')"
`;

const guardMutations = {
  everyRunBodyInterpolatesOnlyAllowedContexts: (text) => text.replace('echo "${{ matrix.shard }}', 'echo ${{ github.head_ref }} "${{ matrix.shard }}'),
  theFailedJobMapCoversEveryGatedJob: (text) => text.replace('name: backend — build', 'name: unit tests'),
};

test('the_guard_known_good_fixture_passes_every_check', () => {
  for (const [name, check] of Object.entries(guardChecks)) {
    assert.deepEqual(check(guardKnownGood), [], `${name} must pass on the known-good fixture`);
  }
});

for (const name of Object.keys(guardChecks)) {
  test(`${name}_fails_on_a_mutated_copy`, () => {
    const mutated = guardMutations[name](guardKnownGood);
    assert.notEqual(mutated, guardKnownGood, `the ${name} mutation must change the fixture`);
    assert.notDeepEqual(guardChecks[name](mutated), [], `${name} must fail on its mutation`);
  });

  test(`${name}_fails_on_a_mutated_ci_yml`, () => {
    const real = name === 'theFailedJobMapCoversEveryGatedJob'
      ? workflow.replace(/^ {4}name: backend — .*$/m, '    name: unit tests')
      : workflow.replace('shard-${{ matrix.shard }}.list', 'shard-${{ github.head_ref }}.list');
    assert.notEqual(real, workflow, `the ${name} mutation must change ci.yml`);
    assert.notDeepEqual(guardChecks[name](real), [], `${name} must fail on a mutated ci.yml`);
  });

  test(`ci_yml_satisfies_${name}`, () => {
    assert.deepEqual(guardChecks[name](workflow), []);
  });
}

// Token isolation. The token that can cancel a run lives in six small jobs that run no repository code;
// the six gated jobs that run it are read-only (SR-1), and every job's permissions are pinned (SR-5).

const cancelKey = (job) => `cancel-${job}`;
const selectiveOnly = "needs.changes.outputs.mode == 'selective'";
const cancelCondition = (job) => `failure() && needs.${job}.result == 'failure' && ${selectiveOnly}`;
const failFastExpression = "${{ needs.changes.outputs.mode == 'selective' }}";
const matrixJobs = ['integration-shards', 'e2e-shards'];
const pinnedPermissions = {
  changes: ['contents: read'],
  'render-leg-gate': ['contents: read'],
  ...Object.fromEntries(testJobs.map((job) => [job, ['contents: read']])),
  ...Object.fromEntries(testJobs.map((job) => [cancelKey(job), ['actions: write']])),
  verdict: ['actions: read', 'contents: read'],
};
const failedJobPrefixes = ['backend', 'frontend', 'integration tests', 'integration shard coverage', 'e2e (Playwright', 'e2e shard coverage'];

const stepEnv = (step) =>
  Object.fromEntries(
    (/^ {8}env:\s*\n((?: {10}.*\n?)*)/m.exec(step?.text ?? '')?.[1] ?? '')
      .split('\n')
      .map((line) => /^ {10}([A-Z_]+): (.*)$/.exec(line))
      .filter(Boolean)
      .map((match) => [match[1], match[2].trim()]),
  );

const isolationChecks = {
  noGatedJobHoldsTheTokenOrCancels(text) {
    return testJobs
      .filter((job) => /GH_TOKEN|github\.token|secrets\.GITHUB_TOKEN|gh run cancel/.test(contentLines(jobBlock(text, job)).join('\n')))
      .map((job) => `${job} must not use the token or call gh run cancel; cancel-${job} does`);
  },

  everyGatedJobHasExactlyOneCancelJobThatFiresOnlyForIt(text) {
    const actual = jobKeys(text).filter((job) => job.startsWith('cancel-')).sort();
    const problems = sameSet(actual, testJobs.map(cancelKey)) ? [] : [`the cancel jobs must be exactly [${testJobs.map(cancelKey).sort()}], got [${actual}]`];
    for (const job of testJobs.filter((candidate) => actual.includes(cancelKey(candidate)))) {
      const cancel = cancelKey(job);
      if (!sameSet(needsOf(text, cancel), [job, 'changes'])) problems.push(`${cancel} must have needs: [${job}, changes] and nothing else, got [${needsOf(text, cancel)}]`);
      if (jobField(text, cancel, 'if') !== cancelCondition(job)) problems.push(`${cancel} if: must be exactly ${cancelCondition(job)}, got: ${jobField(text, cancel, 'if')}`);
    }
    return problems;
  },

  eachCancelJobHoldsActionsWriteAloneAndRunsNoRepositoryCode(text) {
    return testJobs.map(cancelKey).flatMap((cancel) => {
      if (!jobBlock(text, cancel)) return [`${cancel} is missing`];
      const steps = stepsOf(text, cancel);
      const problems = [];
      if (!sameSet(effectivePermissions(text, cancel), ['actions: write'])) problems.push(`${cancel} must hold exactly actions: write, got [${effectivePermissions(text, cancel)}]`);
      if (steps.some((step) => /^\s*uses:/m.test(step.text))) problems.push(`${cancel} must have no uses: step (no checkout, no setup)`);
      if (steps.length !== 1 || !steps[0].run) problems.push(`${cancel} must have exactly one run: step, got ${steps.length} steps`);
      const timeout = Number(/^ {4}timeout-minutes: (\d+)\s*$/m.exec(jobBlock(text, cancel))?.[1]);
      if (!(timeout > 0 && timeout <= 5)) problems.push(`${cancel} must set timeout-minutes of at most 5, got ${timeout}`);
      return problems;
    });
  },

  eachCancelStepTakesTheTokenThroughEnvAnnouncesAndThenCancels(text) {
    return testJobs.flatMap((job) => {
      const cancel = cancelKey(job);
      if (!jobBlock(text, cancel)) return [`${cancel} is missing`];
      const step = stepsOf(text, cancel)[0];
      const env = stepEnv(step);
      const lines = (step?.run ?? '').split('\n').map((line) => line.trim()).filter((line) => line && !/^run:/.test(line));
      const problems = [];
      if (env.GH_TOKEN !== '${{ github.token }}') problems.push(`${cancel}: GH_TOKEN must be \${{ github.token }} in the step env, got: ${env.GH_TOKEN}`);
      if (env.GH_REPO !== '${{ github.repository }}') problems.push(`${cancel}: GH_REPO must be \${{ github.repository }} in the step env, got: ${env.GH_REPO}`);
      if (lines[0] !== `echo "::error title=${job} failed; cancelling the run::${job} failed"`) problems.push(`${cancel}: the first line must be the ::error annotation for ${job}, got: ${lines[0]}`);
      if (lines[1] !== '/usr/bin/gh run cancel "$GITHUB_RUN_ID"' || lines.length !== 2) problems.push(`${cancel}: the run body must end with exactly /usr/bin/gh run cancel "$GITHUB_RUN_ID", got: ${lines.join(' | ')}`);
      return problems;
    });
  },

  noCancelJobNameCanBeMistakenForAGatedJob(text) {
    const prefixes = failedStepMap(text).map(({ prefix }) => prefix);
    return testJobs.flatMap((job) => {
      if (!jobBlock(text, cancelKey(job))) return [`${cancelKey(job)} is missing`];
      const name = jobField(text, cancelKey(job), 'name');
      if (!name) return [`${cancelKey(job)} must have a name:`];
      return prefixes.filter((prefix) => name.startsWith(prefix)).map((prefix) => `${cancelKey(job)}: name "${name}" starts with the failed-job prefix "${prefix}"`);
    });
  },

  theMatrixJobsFailFastOnlyOnASelectivePullRequest(text) {
    return matrixJobs
      .filter((job) => (/^ {6}fail-fast:(.*)$/m.exec(jobBlock(text, job))?.[1].trim() ?? '') !== failFastExpression)
      .map((job) => `${job} strategy.fail-fast must be exactly ${failFastExpression}`);
  },

  everyJobHoldsExactlyItsPinnedPermissions(text) {
    return jobKeys(text).flatMap((job) => {
      if (!(job in pinnedPermissions)) return [`${job} has no row in the pinned-permissions table; add it deliberately`];
      return sameSet(effectivePermissions(text, job), pinnedPermissions[job]) ? [] : [`${job} must hold exactly [${pinnedPermissions[job]}], got [${effectivePermissions(text, job)}]`];
    });
  },
};

const isolationGatedJob = (job) => `  ${job}:
    name: ${job} job
    needs: [changes]
    permissions:
      contents: read
${matrixJobs.includes(job) ? `    strategy:\n      fail-fast: ${failFastExpression}\n` : ''}    steps:
      - name: Work
        run: echo work
`;

const isolationCancelJob = (job) => `  ${cancelKey(job)}:
    name: cancel the run (${job})
    needs: [${job}, changes]
    if: ${cancelCondition(job)}
    runs-on: ubuntu-latest
    permissions:
      actions: write
    timeout-minutes: 2
    steps:
      - name: Cancel the run
        env:
          GH_TOKEN: \${{ github.token }}
          GH_REPO: \${{ github.repository }}
        run: |
          echo "::error title=${job} failed; cancelling the run::${job} failed"
          /usr/bin/gh run cancel "$GITHUB_RUN_ID"
`;

const isolationKnownGood = `permissions:
  contents: read

jobs:
  changes:
    steps:
      - name: Classify
        run: echo changes
${testJobs.map(isolationGatedJob).join('')}${testJobs.map(isolationCancelJob).join('')}  render-leg-gate:
    needs: [e2e-shards, changes]
    steps:
      - name: Report
        run: echo report
  verdict:
    name: verdict
    needs: [changes, ${testJobs.join(', ')}]
    permissions:
      contents: read
      actions: read
    steps:
      - name: Find the jobs that failed a step
        id: failed
        env:
          GH_TOKEN: \${{ github.token }}
        run: |
          jobs="$(gh api x --jq '
            .jobs[] | .name
            | if startswith("backend") then "backend"
              elif startswith("frontend") then "frontend"
              elif startswith("integration tests") then "integration-shards"
              elif startswith("integration shard coverage") then "integration-shard-coverage"
              elif startswith("e2e (Playwright") then "e2e-shards"
              elif startswith("e2e shard coverage") then "e2e-shard-coverage"
              else empty end')"
`;

const dropJob = (text, job) => text.replace(new RegExp(`^ {2}${job}:\\s*\\n(?: {4,}.*\\n)+`, 'm'), '');

const isolationMutations = {
  noGatedJobHoldsTheTokenOrCancels: (text) => text.replace('      - name: Work\n        run: echo work', '      - name: Work\n        run: gh run cancel "$GITHUB_RUN_ID"'),
  everyGatedJobHasExactlyOneCancelJobThatFiresOnlyForIt: (text) => text.replace(` && needs.backend.result == 'failure'`, ''),
  eachCancelJobHoldsActionsWriteAloneAndRunsNoRepositoryCode: (text) =>
    text.replace('  cancel-backend:\n    name: cancel the run (backend)\n    needs: [backend, changes]', '  cancel-backend:\n    name: cancel the run (backend)\n    needs: [backend, changes]\n    steps-ignored: true').replace('    steps:\n      - name: Cancel the run\n        env:', '    steps:\n      - uses: actions/checkout@abc # v4\n      - name: Cancel the run\n        env:'),
  eachCancelStepTakesTheTokenThroughEnvAnnouncesAndThenCancels: (text) => text.replace('          /usr/bin/gh run cancel "$GITHUB_RUN_ID"', '          gh run cancel "$GITHUB_RUN_ID"'),
  noCancelJobNameCanBeMistakenForAGatedJob: (text) => text.replace('name: cancel the run (backend)', 'name: backend — cancel'),
  theMatrixJobsFailFastOnlyOnASelectivePullRequest: (text) => text.replace(`fail-fast: ${failFastExpression}`, 'fail-fast: false'),
  everyJobHoldsExactlyItsPinnedPermissions: (text) => `${text}  stray-job:\n    permissions:\n      contents: read\n    steps:\n      - run: echo new\n`,
};

test('the_isolation_known_good_fixture_passes_every_check', () => {
  for (const [name, check] of Object.entries(isolationChecks)) {
    assert.deepEqual(check(isolationKnownGood), [], `${name} must pass on the known-good fixture`);
  }
});

test('a_missing_cancel_job_fails_the_cancel_set_check', () => {
  assert.notDeepEqual(isolationChecks.everyGatedJobHasExactlyOneCancelJobThatFiresOnlyForIt(dropJob(isolationKnownGood, 'cancel-e2e-shards')), []);
});

for (const name of Object.keys(isolationChecks)) {
  test(`${name}_fails_on_a_mutated_copy`, () => {
    const mutated = isolationMutations[name](isolationKnownGood);
    assert.notEqual(mutated, isolationKnownGood, `the ${name} mutation must change the fixture`);
    assert.notDeepEqual(isolationChecks[name](mutated), [], `${name} must fail on its mutation`);
  });

  test(`ci_yml_satisfies_${name}`, () => {
    assert.deepEqual(isolationChecks[name](workflow), []);
  });
}

// A step that times out concludes `failure`; a job that times out concludes `cancelled`, which neither
// names it nor fires its cancel job. The coverage guard's build is bounded by a step inside the job's.

const minutesOf = (block) => Number(/^ {4,8}timeout-minutes: (\d+)\s*$/m.exec(block)?.[1]);

test('the_integration_shard_coverage_guard_has_headroom_over_its_slowest_run_and_bounds_its_build_by_a_step', () => {
  const job = minutesOf(jobBlock(workflow, 'integration-shard-coverage').split(/^ {6}- /m)[0]);
  assert.ok(job >= 10, `job timeout must give headroom over the 3.1 min maximum, got ${job}`);
  const build = stepsOf(workflow, 'integration-shard-coverage').find((step) => step.name === 'Build integration tests (Release)');
  const step = minutesOf(build?.text);
  assert.ok(step > 0 && step < job, `the build step must carry a timeout-minutes below the job's ${job}, got ${step}`);
});

// Steps that report on a run that already went wrong are exempt: they have to run after a timeout.
const unboundedRunSteps = (text) =>
  testJobs.flatMap((job) => {
    const limit = minutesOf(jobBlock(text, job).split(/^ {6}- /m)[0]);
    return stepsOf(text, job)
      .filter((step) => step.run && !/^ {8}if: .*(always|cancelled)\(\)/m.test(step.text))
      .filter((step) => !(minutesOf(step.text) > 0 && minutesOf(step.text) < limit))
      .map((step) => `${job}: "${step.name}" needs a timeout-minutes below the job's ${limit}`);
  });

test('every_working_run_step_of_a_gated_job_times_out_before_its_job', () => {
  assert.deepEqual(unboundedRunSteps(workflow), []);
});

test('a_step_without_a_limit_or_with_the_limit_of_its_job_is_reported', () => {
  const steps = (limit) => `jobs:\n  frontend:\n    timeout-minutes: 15\n    steps:\n      - name: Test\n${limit}        run: pnpm test\n`;
  assert.equal(unboundedRunSteps(steps('')).length, 1);
  assert.equal(unboundedRunSteps(steps('        timeout-minutes: 15\n')).length, 1);
  assert.deepEqual(unboundedRunSteps(steps('        timeout-minutes: 14\n')), []);
  assert.deepEqual(unboundedRunSteps(steps('        if: always()\n')), []);
});

test('the_e2e_failure_step_prints_dead_resource_output_through_the_scrubber_and_never_tails_the_raw_log', () => {
  const run = stepsOf(workflow, 'e2e-shards').find((step) => step.name === 'AppHost log (on failure or cancellation)')?.run ?? '';
  assert.match(run, /node scripts\/dump-dead-resource-logs\.mjs/);
  assert.doesNotMatch(run, /^\s*tail .*apphost\.log\s*(\|\| true)?$/m, 'apphost.log must not be printed unscrubbed');
});

test('the_disruptive_tests_run_every_night_and_never_on_a_pull_request', () => {
  const nightly = readFileSync(path.join(repositoryRoot, '.github', 'workflows', 'disruptive-tests.yml'), 'utf8');
  assert.match(nightly, /^ {4}- cron: /m);
  assert.match(nightly, /--filter "Category=Disruptive"/);
  assert.doesNotMatch(nightly, /pull_request|push:/);
});

// ---- the selection decides what runs ----

const fieldOf = (step, key) => new RegExp(`^ {8}${key}: (.*)$`, 'm').exec(step?.text ?? '')?.[1].trim() ?? '';
const stepNamed = (text, job, name) => stepsOf(text, job).find((step) => step.name === name);
const selectorStep = (text, job) => stepsOf(text, job).find((step) => step.run.includes('node scripts/ci-select.mjs') && !step.run.includes('ci-select.mjs graph'));
const onceSelective = (name) => `needs.changes.outputs.${name}`;

const selectorEnv = (step) => {
  const env = stepEnv(step);
  const expected = {
    EVENT_NAME: '${{ github.event_name }}',
    BASE_REF: '${{ github.base_ref }}',
    HEAD_REF: '${{ github.head_ref }}',
    HEAD_SHA: '${{ github.event.pull_request.head.sha || github.sha }}',
    MERGED_SHA: '${{ github.sha }}',
  };
  return Object.entries(expected)
    .filter(([key, value]) => env[key] !== value)
    .map(([key, value]) => `${key} must be ${value}, got ${env[key]}`);
};
const selectorArguments = ['--event "$EVENT_NAME"', '--base-ref "$BASE_REF"', '--head-ref "$HEAD_REF"', '--head "$HEAD_SHA"', '--merged "$MERGED_SHA"'];
const missingArguments = (step, wanted) => wanted.filter((argument) => !step.run.includes(argument)).map((argument) => `the selector must get ${argument}`);

const conditions = {
  backend: '',
  frontend: "needs.changes.outputs.frontend != 'none'",
  'integration-shards': "needs.changes.outputs.integration != 'none'",
  'integration-shard-coverage': "needs.changes.outputs.integration_partition_guard == 'true'",
  'e2e-shards': "needs.changes.outputs.e2e == 'true'",
  'e2e-shard-coverage': "needs.changes.outputs.e2e == 'true'",
};

function computesTheSameSelectionAgain(text, job, before) {
  const step = selectorStep(text, job);
  if (!step) return [`${job} must run node scripts/ci-select.mjs`];
  const env = stepEnv(step);
  const problems = [...selectorEnv(step), ...missingArguments(step, [...selectorArguments, '--mode "$SELECT_MODE"', '--base "$BASE_SHA"', '--filters "$RUNNER_TEMP/selection"', '--github-env "$GITHUB_ENV"'])];
  // A full run stays full, even where the second computation would have been narrower.
  if (env.SELECT_MODE !== `\${{ ${onceSelective('mode')} == 'selective' && 'auto' || 'full' }}`) problems.push(`SELECT_MODE must turn everything but selective into full, got ${env.SELECT_MODE}`);
  if (env.BASE_SHA !== `\${{ ${onceSelective('base')} }}`) problems.push(`BASE_SHA must be the base changes selected against, got ${env.BASE_SHA}`);
  if (fieldOf(step, 'continue-on-error') || fieldOf(step, 'if')) problems.push('the selection step must be required');
  if (!/^ {10}fetch-depth: 0$/m.test(jobBlock(text, job))) problems.push(`${job} needs the full history`);
  const steps = stepsOf(text, job);
  const selected = steps.findIndex((candidate) => candidate.text === step.text);
  if (!(selected < stepIndex(steps, before))) problems.push(`the selection must come before ${before}`);
  problems.push(...steps.slice(0, selected).filter((earlier) => fieldOf(earlier, 'if').includes('env.')).map((earlier) => `${earlier.name} reads the selection before it is made`));
  return problems;
}

const selectionChecks = {
  // A step or job that may fail without failing would let the verdict read green.
  noGatedJobContinuesOnError: (text) => testJobs.filter((job) => /^\s+continue-on-error:/m.test(jobBlock(text, job))).map((job) => `${job} must not continue on error`),

  theClassifierIsGone(text) {
    return /classify-ci-diff|outputs\.bucket|steps\.classify|legacy_full/.test(text) ? ['ci.yml must not mention the classifier, its bucket or legacy_full'] : [];
  },

  theSelectorDecides(text) {
    const step = selectorStep(text, 'changes');
    if (!step) return ['the changes job must run node scripts/ci-select.mjs'];
    const problems = [...selectorEnv(step), ...missingArguments(step, [...selectorArguments, '--mode auto', '--base refs/remotes/origin/develop', '--github-output "$GITHUB_OUTPUT"', '--summary "$GITHUB_STEP_SUMMARY"'])];
    if (fieldOf(step, 'continue-on-error')) problems.push('a selector that fails must fail the run');
    if (fieldOf(step, 'if')) problems.push('the selector must always run');
    if (!/^ {10}fetch-depth: 0$/m.test(jobBlock(text, 'changes'))) problems.push('changes needs the full history');
    return problems;
  },

  theChangesJobHandsOverOnlySmallOutputs(text) {
    const id = /^ {8}id: (\S+)$/m.exec(selectorStep(text, 'changes')?.text ?? '')?.[1];
    const outputs = /^ {4}outputs:\n((?: {6}.*\n)+)/m.exec(jobBlock(text, 'changes'))?.[1] ?? '';
    const problems = ['mode', 'reason', 'base', 'integration', 'integration_matrix', 'integration_partition_guard', 'frontend', 'e2e']
      .filter((name) => !outputs.includes(`      ${name}: \${{ steps.${id}.outputs.${name} }}\n`))
      .map((name) => `changes must output ${name} from the selector step`);
    // toJSON(needs) carries every output in one environment variable, and Linux ends a variable at 128 KiB.
    if (/outputs\.selection\b|outputs\.shadow\b/.test(outputs)) problems.push('the selection is too large to be a job output');
    return problems;
  },

  eachGatedJobRunsExactlyWhenTheSelectionSays(text) {
    return testJobs
      .filter((job) => jobField(text, job, 'if') !== conditions[job])
      .map((job) => `${job} if: must be "${conditions[job]}", got "${jobField(text, job, 'if')}"`);
  },

  backendComputesTheSameSelectionAgain: (text) => computesTheSameSelectionAgain(text, 'backend', 'Restore'),

  frontendComputesTheSameSelectionAgain: (text) => computesTheSameSelectionAgain(text, 'frontend', 'Format check'),

  frontendRunsTheRootScriptsUnlessItsSelectionIsNarrower(text) {
    return Object.entries({ 'Format check': 'pnpm format:check', Lint: 'pnpm lint', Typecheck: 'pnpm typecheck', Test: 'pnpm test' }).flatMap(([name, command]) => {
      const step = stepNamed(text, 'frontend', name);
      const problems = step?.run.endsWith(`run: ${command}`) ? [] : [`frontend: ${name} must run ${command}`];
      // Not `== 'all'`: a variable that was never set has to give the whole job.
      if (fieldOf(step, 'if') !== "env.FRONTEND_SCOPE != 'selected'") problems.push(`frontend: ${name} if: got "${fieldOf(step, 'if')}"`);
      return problems;
    });
  },

  backendRestoresBuildsAndFormatsTheSelection(text) {
    const problems = [];
    if (!stepNamed(text, 'backend', 'Restore')?.run.endsWith('dotnet restore "$BUILD_TARGET" -p:Configuration=Release')) problems.push('Restore must restore "$BUILD_TARGET"');
    if (!stepNamed(text, 'backend', 'Build (Release)')?.run.endsWith('dotnet build "$BUILD_TARGET" -c Release --no-restore')) problems.push('Build must build "$BUILD_TARGET"');
    const format = stepNamed(text, 'backend', 'Format check');
    if (!/^name: Format check\n {8}run: dotnet format "\$FORMAT_TARGET" --verify-no-changes --no-restore --exclude-diagnostics IDE1006\n/.test(format?.text ?? '')) problems.push('Format check must be directly followed by its one-line run over "$FORMAT_TARGET"');
    // `none` and not the empty string: a variable that was never set must fail the step, not skip it.
    if (fieldOf(format, 'if') !== "env.FORMAT_TARGET != 'none'") problems.push(`Format check if: got "${fieldOf(format, 'if')}"`);
    const fixture = stepNamed(text, 'backend', 'Docker-free fixture logic tests');
    if (fieldOf(fixture, 'if') !== "env.FIXTURE_LOGIC != 'false'") problems.push(`the fixture logic tests if: got "${fieldOf(fixture, 'if')}"`);
    return problems;
  },

  theIntegrationMatrixComesFromTheSelection(text) {
    const block = jobBlock(text, 'integration-shards');
    const problems = [];
    if (!block.includes('      matrix: ${{ fromJSON(needs.changes.outputs.integration_matrix) }}\n')) problems.push('the matrix must come from integration_matrix');
    const env = stepEnv(stepNamed(text, 'integration-shards', 'Run integration tests'));
    if (env.SHARD !== '${{ matrix.slice.shard }}' || env.CONTEXTS !== '${{ matrix.slice.contexts }}' || env.SLICE !== '${{ matrix.slice.key }}') problems.push('the run step must take its slice through env:');
    if (!block.includes('name: integration-test-results-${{ matrix.slice.key }}\n')) problems.push('the artifact must be named after the slice');
    return problems;
  },
};

const selectionMutations = {
  noGatedJobContinuesOnError: (text) => text.replace('      - name: Test the selected packages\n', '      - name: Test the selected packages\n        continue-on-error: true\n'),
  theClassifierIsGone: (text) => `${text}\n# scripts/classify-ci-diff.sh\n`,
  theSelectorDecides: (text) => text.replace('--mode auto', '--mode shadow'),
  theChangesJobHandsOverOnlySmallOutputs: (text) => text.replace('      mode: ', '      selection: ${{ steps.select.outputs.selection }}\n      mode: '),
  eachGatedJobRunsExactlyWhenTheSelectionSays: (text) => text.replace("needs.changes.outputs.integration != 'none'", "needs.changes.outputs.integration == 'all'"),
  backendComputesTheSameSelectionAgain: (text) => text.replace("needs.changes.outputs.mode == 'selective' && 'auto' || 'full'", "'auto'"),
  frontendComputesTheSameSelectionAgain: (text) => text.replace(jobBlock(text, 'frontend'), jobBlock(text, 'frontend').replace('--base "$BASE_SHA"', '--base develop')),
  frontendRunsTheRootScriptsUnlessItsSelectionIsNarrower: (text) => text.replace("env.FRONTEND_SCOPE != 'selected'", "env.FRONTEND_SCOPE == 'all'"),
  backendRestoresBuildsAndFormatsTheSelection: (text) => text.replace('dotnet build "$BUILD_TARGET"', 'dotnet build SmartSentinelEye.slnx'),
  theIntegrationMatrixComesFromTheSelection: (text) => text.replace('fromJSON(needs.changes.outputs.integration_matrix)', 'fromJSON(\'{"slice":[]}\')'),
};

for (const [name, check] of Object.entries(selectionChecks)) {
  test(`ci_yml_satisfies_${name}`, () => {
    assert.deepEqual(check(workflow), []);
  });

  test(`${name}_fails_on_a_mutated_ci_yml`, () => {
    const mutated = selectionMutations[name](workflow);
    assert.notEqual(mutated, workflow, `the ${name} mutation must change ci.yml`);
    assert.notDeepEqual(check(mutated), [], `${name} must fail on its mutation`);
  });
}

test('a_full_run_compares_the_project_graph_with_msbuild', () => {
  const step = stepsOf(workflow, 'backend').find((candidate) => candidate.run.includes('node scripts/ci-select.mjs graph --verify-msbuild'));
  assert.equal(fieldOf(step, 'if'), "(success() || failure()) && needs.changes.outputs.mode == 'full'");
});

test('the_node_guards_run_in_backend_even_when_an_earlier_step_failed', () => {
  const guards = stepsOf(workflow, 'backend').find((step) => step.run.includes('pnpm test:guards'));
  assert.equal(fieldOf(guards, 'if'), 'success() || failure()');
});

// What the verdict expects has to be what ci.yml starts, or a skipped job reads as one that was left out.
const holds = (condition, outputs) => {
  if (!condition) return true;
  const [, name, operator, value] = /^needs\.changes\.outputs\.(\w+) (==|!=) '([^']*)'$/.exec(condition) ?? [];
  assert.ok(name, `this test cannot read the condition ${condition}`);
  return operator === '==' ? outputs[name] === value : outputs[name] !== value;
};

test('the_verdict_expects_exactly_the_jobs_ci_yml_starts', () => {
  const booleans = ['true', 'false'];
  const selections = ['none', 'selected', 'all'].flatMap((frontend) => booleans.map((e2e) => ({ frontend, e2e })));
  for (const browser of selections) {
    for (const integration of ['none', 'contexts', 'all']) {
      for (const guard of booleans) {
        const outputs = { mode: 'selective', ...browser, integration, integration_partition_guard: guard };
        const started = testJobs.filter((job) => holds(jobField(workflow, job, 'if'), outputs));
        const needs = { changes: { result: 'success', outputs }, ...Object.fromEntries(testJobs.map((job) => [job, { result: started.includes(job) ? 'success' : 'skipped' }])) };
        const decision = decide({ needs });
        assert.deepEqual(decision.notSelected.map((entry) => entry.job), testJobs.filter((job) => !started.includes(job)), JSON.stringify(outputs));
        assert.equal(decision.red, false, JSON.stringify(outputs));
      }
    }
  }
});

// The slice steps are run as written, against a dotnet that records what it was asked.
const bodyOf = (step) => /^ {8}run: \|\n((?:(?: {10}.*)?\n)+)/m.exec(`${step?.text ?? ''}\n`)?.[1].replace(/^ {10}/gm, '') ?? '';

function runStep(job, name, env, { listing = '', tool = 'dotnet', exit = 0 } = {}) {
  const directory = mkdtempSync(path.join(tmpdir(), 'ci-step-'));
  const calls = path.join(directory, 'calls');
  writeFileSync(path.join(directory, 'listing'), listing);
  writeFileSync(path.join(directory, tool), `#!/bin/sh\nprintf '%s\\n' "$@" >> '${calls}'\ncat '${path.join(directory, 'listing')}'\nprintf '%s' "$INTEGRATION_REQUEST_LOG" > '${path.join(directory, 'log-name')}'\nif [ -n "$INTEGRATION_REQUEST_LOG" ]; then mkdir -p "$(dirname "$INTEGRATION_REQUEST_LOG")" && echo x > "$INTEGRATION_REQUEST_LOG"; fi\nexit ${exit}\n`);
  chmodSync(path.join(directory, tool), 0o755);
  mkdirSync(path.join(directory, 'tests/Integration.Tests/ci-shards'), { recursive: true });
  writeFileSync(path.join(directory, 'tests/Integration.Tests/ci-shards/shard-2.filter'), 'FullyQualifiedName~Two');
  const summary = path.join(directory, 'summary');
  writeFileSync(summary, '');
  const result = spawnSync('bash', ['--noprofile', '--norc', '-eo', 'pipefail', '-c', bodyOf(stepNamed(workflow, job, name))], {
    cwd: directory,
    encoding: 'utf8',
    env: { PATH: `${directory}${path.delimiter}${process.env.PATH}`, GITHUB_WORKSPACE: directory, RUNNER_TEMP: directory, GITHUB_STEP_SUMMARY: summary, ...env },
  });
  const read = (file) => (existsSync(file) ? readFileSync(file, 'utf8') : '');
  const args = read(calls).split('\n').filter(Boolean);
  return { status: result.status, stderr: result.stderr, args, filter: args[args.indexOf('--filter') + 1], logName: path.basename(read(path.join(directory, 'log-name'))), summary: read(summary) };
}

const CATEGORIES = 'Category!=Measurement&Category!=Disruptive&Category!=Maintenance';
const runTests = (env) => runStep('integration-shards', 'Run integration tests', env);

test('a_shard_runs_its_filter_file_under_the_category_clause', () => {
  const run = runTests({ SHARD: '2', CONTEXTS: '', SLICE: '2-of-4' });
  assert.equal(run.status, 0, run.stderr);
  assert.equal(run.filter, `(FullyQualifiedName~Two)&${CATEGORIES}`);
  assert.equal(run.logName, 'shard-2.jsonl');
});

test('a_context_slice_runs_the_namespaces_of_its_contexts', () => {
  const run = runTests({ SHARD: '', CONTEXTS: 'Automation ServiceDefaults', SLICE: 'contexts' });
  assert.equal(run.status, 0, run.stderr);
  assert.equal(run.filter, `(FullyQualifiedName~SmartSentinelEye.Integration.Tests.Automation.|FullyQualifiedName~SmartSentinelEye.Integration.Tests.ServiceDefaults.)&${CATEGORIES}`);
  assert.equal(run.logName, 'shard-contexts.jsonl');
});

test('a_slice_that_names_neither_a_shard_nor_a_context_fails_without_running', () => {
  const run = runTests({ SHARD: '', CONTEXTS: '', SLICE: '' });
  assert.notEqual(run.status, 0);
  assert.deepEqual(run.args, []);
});

test('a_context_without_a_runnable_test_is_reported', () => {
  const listing = '  SmartSentinelEye.Integration.Tests.ServiceDefaults.SomeTests.It_runs\n';
  const run = runStep('integration-shards', 'Report the contexts without a runnable test', { CONTEXTS: 'Automation ServiceDefaults' }, { listing });
  assert.equal(run.status, 0, run.stderr);
  assert.equal(run.filter, CATEGORIES);
  assert.equal(run.summary, 'integration: the Automation folder contains no runnable test\n');
});

for (const [selection, expected] of [['none', false], ['/tmp/x/selection.json', true]]) {
  test(`the_coverage_gate_${expected ? 'gets' : 'does_not_get'}_a_selection_when_it_is_${expected ? 'a_file' : 'none'}`, () => {
    const run = runStep('backend', 'Unit + architecture tests + coverage gate (ADR-0065)', { COVERAGE_SELECTION: selection }, { tool: 'pwsh' });
    assert.equal(run.status, 0, run.stderr);
    assert.deepEqual(run.args, ['scripts/coverage-check.ps1', '-Configuration', 'Release', '-NoBuild', ...(expected ? ['-Selection', selection] : [])]);
  });
}

// ---- the frontend job of a narrower selection ----

const SELECTED = { FRONTEND_SCOPE: 'selected', FRONTEND_FILTERS: '--filter @x/kiosk-web --filter @x/shared' };

for (const [name, script] of [['Lint the selected packages', 'lint'], ['Typecheck the selected packages', 'typecheck'], ['Test the selected packages', 'test']]) {
  test(`${name.replaceAll(' ', '_')}_runs_${script}_for_exactly_those_one_at_a_time`, () => {
    const run = runStep('frontend', name, SELECTED, { tool: 'pnpm' });
    assert.equal(run.status, 0, run.stderr);
    assert.deepEqual(run.args, ['-r', '--workspace-concurrency=1', '--fail-if-no-match', '--filter', '@x/kiosk-web', '--filter', '@x/shared', script]);
    assert.equal(fieldOf(stepNamed(workflow, 'frontend', name), 'if'), "env.FRONTEND_SCOPE == 'selected' && env.FRONTEND_FILTERS != 'none'");
  });
}

for (const name of ['Format check of the changed files', 'Lint the selected packages', 'Typecheck the selected packages', 'Test the selected packages', 'Lint and typecheck the e2e files']) {
  test(`${name.replaceAll(' ', '_')}_fails_when_its_tool_fails`, () => {
    const list = path.join(mkdtempSync(path.join(tmpdir(), 'ci-prettier-')), 'files');
    writeFileSync(list, 'apps/a.ts\0');
    assert.notEqual(runStep('frontend', name, { ...SELECTED, PRETTIER_FILES: list }, { tool: 'pnpm', exit: 1 }).status, 0);
  });
}

test('the_e2e_files_are_linted_and_typechecked_when_they_changed', () => {
  const name = 'Lint and typecheck the e2e files';
  const run = runStep('frontend', name, SELECTED, { tool: 'pnpm' });
  assert.deepEqual(run.args, ['lint:e2e', 'typecheck:e2e']);
  assert.equal(fieldOf(stepNamed(workflow, 'frontend', name), 'if'), "env.FRONTEND_SCOPE == 'selected' && env.E2E_LINT != 'false'");
});

test('prettier_gets_each_changed_file_as_one_argument', () => {
  const name = 'Format check of the changed files';
  const list = path.join(mkdtempSync(path.join(tmpdir(), 'ci-prettier-')), 'files');
  writeFileSync(list, 'apps/a b.ts\0e2e/$(x).ts\0');
  const run = runStep('frontend', name, { ...SELECTED, PRETTIER_FILES: list }, { tool: 'pnpm' });
  assert.equal(run.status, 0, run.stderr);
  assert.deepEqual(run.args, ['exec', 'prettier', '--check', 'apps/a b.ts', 'e2e/$(x).ts']);
  assert.equal(fieldOf(stepNamed(workflow, 'frontend', name), 'if'), "env.FRONTEND_SCOPE == 'selected' && env.PRETTIER_FILES != 'none'");
});
