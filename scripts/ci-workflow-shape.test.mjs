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

  theRenderLegGateIsReportOnlyAndGatedOnTheFullBucket(text) {
    const problems = [];
    if (jobField(text, 'render-leg-gate', 'needs') !== '[e2e-shards, changes]') problems.push(`render-leg-gate needs must be [e2e-shards, changes], got: ${jobField(text, 'render-leg-gate', 'needs')}`);
    const condition = "always() && needs.changes.outputs.bucket == 'full'";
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
    if: needs.changes.outputs.bucket != 'backend'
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
    if: always() && needs.changes.outputs.bucket == 'full'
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
  theRenderLegGateIsReportOnlyAndGatedOnTheFullBucket: (text) => text.replace('needs: [e2e-shards, changes]', 'needs: [e2e-shards]'),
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

// Phase 6 findings. A push, a schedule and a manual run are never selective (IR-1); the verdict covers
// every job in the workflow (IR-2); a self-cancelling job says so before it cancels (IR-3); and a push or
// schedule verdict reports its commit range without being able to change the conclusion (IR-4).

const changesBaseSha = (text) => /^ {10}BASE_SHA: (.*)$/m.exec(jobBlock(text, 'changes'))?.[1].trim() ?? '';
const isolatedJobs = new Set(['changes', 'verdict', 'render-leg-gate']);
const isIsolated = (job) => isolatedJobs.has(job) || job.startsWith('cancel-');

const phase6Checks = {
  baseShaIsEmptyUnlessAPullRequestIntoANonMainBase(text) {
    const expression = changesBaseSha(text);
    const problems = [];
    if (!expression) return ['the changes job must set BASE_SHA'];
    if (/github\.event\.before/.test(expression)) problems.push(`BASE_SHA must not use github.event.before: ${expression}`);
    if (/'push'|'schedule'|'workflow_dispatch'/.test(expression)) problems.push(`BASE_SHA must not branch on another event: ${expression}`);
    if (!/github\.event_name == 'pull_request'/.test(expression)) problems.push(`BASE_SHA must require a pull_request: ${expression}`);
    if (!/github\.base_ref != 'main'/.test(expression)) problems.push(`BASE_SHA must exclude a base of main: ${expression}`);
    if (!/github\.event\.pull_request\.base\.sha/.test(expression)) problems.push(`BASE_SHA must be the pull request base sha: ${expression}`);
    if (!/\|\| ''\s*\}\}$/.test(expression)) problems.push(`BASE_SHA must fall back to the empty string: ${expression}`);
    return problems;
  },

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

const phase6KnownGood = graphKnownGood
  .replace('jobs:\n  changes:\n    runs-on: ubuntu-latest\n    steps:\n      - name: Classify\n        run: echo changes\n',
    `jobs:
  changes:
    runs-on: ubuntu-latest
    steps:
      - name: Classify
        env:
          BASE_SHA: \${{ github.event_name == 'pull_request' && github.base_ref != 'main' && github.event.pull_request.base.sha || '' }}
        run: echo changes
`)
  .replace(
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
  baseShaIsEmptyUnlessAPullRequestIntoANonMainBase: (text) =>
    text.replace("github.event_name == 'pull_request' && github.base_ref != 'main' && github.event.pull_request.base.sha || ''", "github.event_name == 'pull_request' && github.event.pull_request.base.sha || github.event_name == 'push' && github.event.before || ''"),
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
      : workflow.replace('shard-${{ matrix.shard }}.filter', 'shard-${{ github.head_ref }}.filter');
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
const selectiveOnly = "github.event_name == 'pull_request' && github.base_ref != 'main'";
const cancelCondition = (job) => `failure() && needs.${job}.result == 'failure' && ${selectiveOnly}`;
const failFastExpression = '${{ github.event_name == \'pull_request\' && github.base_ref != \'main\' }}';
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
      if (!sameSet(needsOf(text, cancel), [job])) problems.push(`${cancel} must have needs: [${job}] and nothing else, got [${needsOf(text, cancel)}]`);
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
    needs: [${job}]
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
    text.replace('  cancel-backend:\n    name: cancel the run (backend)\n    needs: [backend]', '  cancel-backend:\n    name: cancel the run (backend)\n    needs: [backend]\n    steps-ignored: true').replace('    steps:\n      - name: Cancel the run\n        env:', '    steps:\n      - uses: actions/checkout@abc # v4\n      - name: Cancel the run\n        env:'),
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

// ---- the selector in shadow ----

const shadowChecks = {
  theClassifierStillDecides(text) {
    const bucket = /^ {6}bucket: (.*)$/m.exec(jobBlock(text, 'changes'))?.[1];
    return bucket === '${{ steps.classify.outputs.bucket }}' ? [] : [`the bucket must come from the classifier, got ${bucket}`];
  },

  theShadowSelectionCannotFailTheRun(text) {
    const step = stepsOf(text, 'changes').find((candidate) => candidate.run.includes('node scripts/ci-select.mjs'));
    if (!step) return ['the changes job must run node scripts/ci-select.mjs'];
    const problems = [];
    if (!/--mode shadow/.test(step.run)) problems.push('the selector must run with --mode shadow');
    if (!/^ {8}continue-on-error: true *$/m.test(step.text)) problems.push('the shadow step must be continue-on-error: true');
    if (!/^ {8}timeout-minutes: 1 *$/m.test(step.text)) problems.push('a hanging selector must not use up the job\'s own limit');
    if (!/^ {10}HEAD_SHA: \$\{\{ github\.event\.pull_request\.head\.sha \|\| github\.sha \}\}$/m.test(step.text)) problems.push('the selector must see the head of the pull request, not its merge commit');
    return problems;
  },

  // toJSON(needs) carries every output in one environment variable, and Linux ends a variable at 128 KiB.
  theSelectionItselfIsNotAnOutputOfTheChangesJob(text) {
    return /outputs\.selection\b/.test(jobBlock(text, 'changes')) ? ['the selection is too large to be a job output'] : [];
  },

  aFullRunComparesTheProjectGraphWithMsbuild(text) {
    const step = stepsOf(text, 'backend').find((candidate) => candidate.run.includes('node scripts/ci-select.mjs graph --verify-msbuild'));
    const condition = /^ {8}if: (.*)$/m.exec(step?.text ?? '')?.[1];
    return condition === "(success() || failure()) && needs.changes.outputs.mode == 'full'" ? [] : [`backend must run the graph check when the mode is full, got if: ${condition}`];
  },

  theVerdictReceivesTheShadowSelection(text) {
    const decide = stepsOf(text, 'verdict').find((step) => step.run.includes('node scripts/ci-verdict.mjs'));
    return /^ {10}SHADOW_JSON: \$\{\{ needs\.changes\.outputs\.shadow \}\}$/m.test(decide?.text ?? '') ? [] : ['the Decide step must receive SHADOW_JSON through env:'];
  },
};

const shadowMutations = {
  theClassifierStillDecides: (text) => text.replace('steps.classify.outputs.bucket', 'steps.select.outputs.mode'),
  theShadowSelectionCannotFailTheRun: (text) => text.replace('        continue-on-error: true\n        timeout-minutes: 1\n', '        timeout-minutes: 1\n'),
  theSelectionItselfIsNotAnOutputOfTheChangesJob: (text) => text.replace('      shadow: ', '      selection: ${{ steps.select.outputs.selection }}\n      shadow: '),
  aFullRunComparesTheProjectGraphWithMsbuild: (text) => text.replace("        if: (success() || failure()) && needs.changes.outputs.mode == 'full'\n", ''),
  theVerdictReceivesTheShadowSelection: (text) => text.replace(/^ {10}SHADOW_JSON:.*\n/m, ''),
};

for (const [name, check] of Object.entries(shadowChecks)) {
  test(`ci_yml_satisfies_${name}`, () => {
    assert.deepEqual(check(workflow), []);
  });

  test(`${name}_fails_on_a_mutated_ci_yml`, () => {
    const mutated = shadowMutations[name](workflow);
    assert.notEqual(mutated, workflow, `the ${name} mutation must change ci.yml`);
    assert.notDeepEqual(check(mutated), [], `${name} must fail on its mutation`);
  });
}
