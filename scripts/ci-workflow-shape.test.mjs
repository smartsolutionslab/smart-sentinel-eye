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
const cancelIf = "failure() && github.event_name == 'pull_request' && github.base_ref != 'main'";
const tokenPattern = /GH_TOKEN|github\.token|secrets\.GITHUB_TOKEN/;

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

  everyTestJobEndsWithTheCancelStep(text) {
    return testJobs.flatMap((job) => {
      const last = stepsOf(text, job).at(-1);
      if (!last) return [`${job} has no steps`];
      const problems = [];
      if (!/gh run cancel "\$GITHUB_RUN_ID"/.test(last.run)) problems.push(`${job}: the last step must run gh run cancel "$GITHUB_RUN_ID"`);
      if (!new RegExp(`^ {8}if: ${cancelIf.replace(/[()&|.]/g, '\\$&')} *$`, 'm').test(last.text)) problems.push(`${job}: the last step must carry if: ${cancelIf}`);
      return problems;
    });
  },

  theTestJobsHoldContentsReadAndActionsWriteOnly(text) {
    return testJobs
      .filter((job) => {
        const lines = /^ {4}permissions:\s*\n((?: {6}.*\n)+)/m.exec(jobBlock(text, job))?.[1].split('\n').map((line) => line.trim()).filter(Boolean).sort() ?? [];
        return !sameSet(lines, ['actions: write', 'contents: read']);
      })
      .map((job) => `${job} must hold exactly contents: read and actions: write`);
  },

  theTokenAppearsOnlyInTheCancelStepEnv(text) {
    return testJobs.flatMap((job) => {
      const steps = stepsOf(text, job);
      const last = steps.at(-1);
      const problems = steps.slice(0, -1).filter((step) => tokenPattern.test(step.text)).map(() => `${job}: the token must not appear before the cancel step`);
      if (!last || !/^ {8}env:\s*\n(?: {10}.*\n)*? {10}GH_TOKEN: .*(github\.token|secrets\.GITHUB_TOKEN)/m.test(last.text)) problems.push(`${job}: the cancel step must take the token through env:`);
      if (last && tokenPattern.test(last.run)) problems.push(`${job}: the token must not appear in a run body`);
      return problems;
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

const graphStep = (job, withCancel = true) => `  ${job}:
    needs: [changes]
    if: needs.changes.outputs.bucket != 'backend'
    permissions:
      contents: read
      actions: write
    steps:
      - name: Work
        run: echo work
${
  withCancel
    ? `      - name: Cancel the run on a selective failure
        if: ${cancelIf}
        env:
          GH_TOKEN: \${{ github.token }}
        run: gh run cancel "$GITHUB_RUN_ID"
`
    : ''
}`;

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
  everyTestJobEndsWithTheCancelStep: (text) => text.replace(`        if: ${cancelIf}\n`, `        if: failure()\n`),
  theTestJobsHoldContentsReadAndActionsWriteOnly: (text) => text.replace('      contents: read\n      actions: write\n    steps:\n      - name: Work', '      contents: read\n    steps:\n      - name: Work'),
  theTokenAppearsOnlyInTheCancelStepEnv: (text) => text.replace('        run: echo work', '        env:\n          GH_TOKEN: ${{ github.token }}\n        run: echo work'),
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
    const expected = jobKeys(text).filter((job) => !isolatedJobs.has(job));
    const actual = needsOf(text, 'verdict').filter((job) => job !== 'changes');
    return sameSet(actual, expected)
      ? []
      : [`verdict needs [${actual}] but the jobs besides changes, verdict and render-leg-gate are [${[...expected].sort()}]`];
  },

  everyCancelStepNamesItsJobInAnErrorAnnotationFirst(text) {
    return testJobs.flatMap((job) => {
      const run = stepsOf(text, job).at(-1)?.run ?? '';
      const annotation = run.search(new RegExp(`::error[^\\n]*\\b${job}\\b[^\\n]*failed`));
      const cancel = run.indexOf('gh run cancel');
      if (annotation === -1) return [`${job}: the cancel step must emit an ::error annotation naming ${job} and saying it failed`];
      return annotation < cancel ? [] : [`${job}: the ::error annotation must come before gh run cancel`];
    });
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
  .replaceAll('        run: gh run cancel "$GITHUB_RUN_ID"\n', (match, offset, text) => {
    const job = /^ {2}([A-Za-z0-9_-]+):\s*$/gm;
    let name;
    for (const found of text.slice(0, offset).matchAll(job)) name = found[1];
    return `        run: |\n          echo "::error title=${name} failed; cancelling the run::${name} failed"\n          gh run cancel "$GITHUB_RUN_ID"\n`;
  })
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
  everyCancelStepNamesItsJobInAnErrorAnnotationFirst: (text) => text.replace(/ {10}echo "::error[^\n]*\n/, ''),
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
