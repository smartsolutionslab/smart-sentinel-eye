import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { chmodSync, mkdtempSync, readFileSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { changed, commit, createRepository, git, miniatureTree, projectPath, write } from './ci-select-test-tree.mjs';
import { findGraphViolations, openRevision, projectGraph } from './ci-select-revision.mjs';
import { select, workflowScripts } from './ci-select.mjs';

const here = path.dirname(fileURLToPath(import.meta.url));
const script = path.join(here, 'ci-select.mjs');
const repositoryRoot = path.resolve(here, '..');
const adr = 'docs/adr/0002-new.md';

const ownerOf = (selection, file) => selection.paths.find((entry) => entry.path === file)?.owner;

function expectFull(selection, reason) {
  assert.equal(selection.mode, 'full', JSON.stringify(selection));
  assert.match(selection.reason, reason);
}

// ---- modes ----

for (const event of ['push', 'schedule', 'workflow_dispatch']) {
  test(`A_${event}_run_is_full`, () => {
    expectFull(select({ ...changed([adr]), event }), new RegExp(event));
  });
}

test('A_pull_request_into_main_is_full', () => {
  expectFull(select({ ...changed([adr]), baseRef: 'main' }), /into main/);
});

for (const file of ['apps/kiosk-web/.prettierrc.json', 'e2e/prettier.config.mjs', 'apps/shared/.prettierignore']) {
  test(`${file}_is_full_because_it_changes_what_other_files_must_look_like`, () => {
    expectFull(select(changed([file])), /is read by every job/);
  });
}

for (const headRef of ['hotfix/broken-login', 'release/1.2.0']) {
  test(`A_pull_request_from_${headRef}_is_full_because_the_same_commit_goes_to_main`, () => {
    expectFull(select({ ...changed([adr]), headRef }), /also go to main/);
  });
}

test('A_pull_request_into_develop_is_selective', () => {
  assert.equal(select(changed([adr])).mode, 'selective');
});

test('A_full_run_can_be_asked_for', () => {
  expectFull(select({ ...changed([adr]), mode: 'full' }), /asked for/);
});

test('A_stacked_pull_request_covers_its_parents_changes_too', () => {
  const { directory, base } = createRepository();
  write(directory, 'src/Automation/Domain/Parent.cs', '\n');
  commit(directory);
  write(directory, adr, '\n');
  const head = commit(directory);
  const selection = select({ cwd: directory, base, head, event: 'pull_request', baseRef: 'feat/parent' });
  assert.deepEqual(selection.paths.map((entry) => entry.path).sort(), [adr, 'src/Automation/Domain/Parent.cs']);
});

test('A_tag_named_like_the_develop_branch_does_not_shorten_the_diff', () => {
  const { directory, base } = createRepository();
  git(directory, 'update-ref', 'refs/remotes/origin/develop', base);
  write(directory, 'src/Automation/Domain/First.cs', '\n');
  git(directory, 'tag', 'origin/develop', commit(directory));
  write(directory, adr, '\n');
  commit(directory);
  const result = spawnSync(process.execPath, [script, '--json', '-'], { cwd: directory, encoding: 'utf8' });
  assert.deepEqual(JSON.parse(result.stdout).paths.map((entry) => entry.path).sort(), [adr, 'src/Automation/Domain/First.cs']);
});

test('What_landed_on_develop_after_the_branch_is_not_part_of_the_diff', () => {
  const { directory, base } = createRepository();
  git(directory, 'switch', '-q', '-c', 'feature');
  write(directory, adr, '\n');
  const head = commit(directory);
  git(directory, 'switch', '-q', 'develop');
  write(directory, 'global.json', '{}\n');
  commit(directory);
  assert.notEqual(git(directory, 'rev-parse', 'develop'), base);
  assert.deepEqual(select({ cwd: directory, base: 'develop', head, event: 'pull_request' }).paths.map((entry) => entry.path), [adr]);
});

test('A_test_project_that_landed_on_develop_after_the_branch_is_selected_from_the_merge_commit', () => {
  const { directory } = createRepository();
  git(directory, 'switch', '-q', '-c', 'feature');
  write(directory, 'src/Automation/Domain/New.cs', '\n');
  const head = commit(directory);
  git(directory, 'switch', '-q', 'develop');
  const files = miniatureTree();
  const late = projectPath('Late.Tests');
  write(directory, late, files[projectPath('Automation.Domain.Tests')]);
  write(directory, 'SmartSentinelEye.slnx', files['SmartSentinelEye.slnx'].replace('</Solution>', `  <Project Path="${late}" />\n</Solution>`));
  commit(directory);
  git(directory, 'merge', '-q', '--no-edit', 'feature');
  const merged = git(directory, 'rev-parse', 'HEAD');
  const selection = select({ cwd: directory, base: 'develop~1', head, merged, event: 'pull_request' });
  assert.deepEqual(selection.paths.map((entry) => entry.path), ['src/Automation/Domain/New.cs']);
  assert.ok(selection.dotnet.testProjects.includes(late));
});

// ---- ownership ----

test('A_file_belongs_to_the_nearest_project', () => {
  const selection = select(changed(['src/CameraCatalog/Domain/Camera/New.cs', 'tests/Integration.Tests/ci-shards/x.filter']));
  assert.deepEqual(ownerOf(selection, 'src/CameraCatalog/Domain/Camera/New.cs'), { kind: 'dotnet', projects: [projectPath('CameraCatalog.Domain')] });
  assert.deepEqual(ownerOf(selection, 'tests/Integration.Tests/ci-shards/x.filter').projects, [projectPath('Integration.Tests')]);
});

test('A_moved_file_counts_under_its_old_and_its_new_owner', () => {
  const selection = select(
    changed((directory) => {
      git(directory, 'mv', 'src/Automation/Domain/Code.cs', 'src/Identity/Domain/Moved.cs');
    }),
  );
  assert.deepEqual(ownerOf(selection, 'src/Automation/Domain/Code.cs').projects, [projectPath('Automation.Domain')]);
  assert.deepEqual(ownerOf(selection, 'src/Identity/Domain/Moved.cs').projects, [projectPath('Identity.Domain')]);
});

for (const target of ['docs/adr/Moved.md', 'specs/Moved.md']) {
  test(`A_file_moved_out_of_src_into_${path.dirname(target)}_still_belongs_to_its_project`, () => {
    const selection = select(changed((directory) => git(directory, 'mv', 'src/Automation/Domain/Code.cs', target)));
    assert.equal(ownerOf(selection, 'src/Automation/Domain/Code.cs').kind, 'dotnet');
  });
}

for (const folder of ['src/Automation/Domain', 'tests/Automation.Domain.Tests']) {
  test(`Deleting_${folder}_but_not_its_line_in_the_solution_is_full`, () => {
    expectFull(select(changed((directory) => git(directory, 'rm', '-q', '-r', folder))), /project graph cannot be read/);
  });

  test(`Deleting_${folder}_and_its_line_in_the_solution_is_full`, () => {
    const change = (directory) => {
      git(directory, 'rm', '-q', '-r', folder);
      const solution = miniatureTree()['SmartSentinelEye.slnx'];
      const kept = solution.split('\n').filter((line) => !line.includes(`"${folder}/`));
      write(directory, 'SmartSentinelEye.slnx', kept.join('\n'));
      for (const [file, text] of Object.entries(miniatureTree())) {
        if (file.endsWith('.csproj') && !file.startsWith(folder)) write(directory, file, text.replace(/ {4}<ProjectReference[^\n]*Automation\.Domain\.csproj[^\n]*\n/, ''));
      }
    };
    expectFull(select(changed(change)), /SmartSentinelEye\.slnx is read by every job/);
  });
}

test('Each_other_kind_of_path_has_its_owner', () => {
  const selection = select(changed(['apps/shared/src/new.ts', 'e2e/new.spec.ts', 'playwright.config.ts', adr, 'scripts/not-run.mjs']));
  assert.equal(selection.mode, 'selective');
  assert.deepEqual(ownerOf(selection, 'apps/shared/src/new.ts'), { kind: 'frontend', directory: 'apps/shared' });
  assert.equal(ownerOf(selection, 'e2e/new.spec.ts').kind, 'e2e');
  assert.equal(ownerOf(selection, 'playwright.config.ts').kind, 'e2e');
  assert.equal(ownerOf(selection, adr).kind, 'guards');
  assert.equal(ownerOf(selection, 'scripts/not-run.mjs').kind, 'guards');
});

for (const file of ['specs/999-x/spec.md', 'CLAUDE.md', '.specify/memory/constitution.md', '.claude/agents/x.md', 'docs/runbooks/x.md', 'docs/design/x.md', 'docs/adr/0161-ü.md', 'deploy/helm/x.yaml', 'README.md']) {
  test(`${file}_selects_nothing_beyond_the_guards`, () => {
    const selection = select(changed([file]));
    assert.equal(selection.mode, 'selective');
    assert.deepEqual(selection.paths, [{ path: file, owner: { kind: 'guards' } }]);
  });
}

// ---- paths that force a full run ----

for (const file of [
  'Directory.Build.props',
  'src/Directory.Build.targets',
  'Directory.Packages.props',
  'global.json',
  '.editorconfig',
  '.gitattributes',
  'NuGet.config',
  'SmartSentinelEye.slnx',
  'BannedSymbols.txt',
  'build/guards/x.txt',
  'SonarLint.xml',
  '.config/dotnet-tools.json',
  'package.json',
  'pnpm-lock.yaml',
  'pnpm-workspace.yaml',
  'tsconfig.base.json',
  'eslint.config.mjs',
  'eslint.frontend-imports.mjs',
  '.prettierrc.json',
  '.prettierignore',
  '.github/workflows/other.yml',
  '.github/actions/x/action.yml',
  'scripts/run.mjs',
  'scripts/imported.mjs',
]) {
  test(`${file}_is_read_by_every_job_and_forces_a_full_run`, () => {
    const change = (directory) => {
      const content = miniatureTree()[file] ?? '';
      write(directory, file, `${content}\n`);
      write(directory, adr, '\n');
    };
    const selection = select(changed(change));
    assert.equal(selection.mode, 'full');
    assert.ok(selection.reason.startsWith(`${file} `), selection.reason);
  });
}

test('A_script_the_workflow_stopped_running_still_forces_a_full_run', () => {
  const selection = select(
    changed((directory) => {
      write(directory, 'scripts/run.mjs', '\n');
      write(directory, 'scripts/imported.mjs', 'changed\n');
    }),
  );
  assert.equal(ownerOf(selection, 'scripts/imported.mjs').kind, 'global');
});

for (const file of ['new-root-file.txt', 'apps/CLAUDE.md', 'apps/no-package/x.ts', 'src/docs/adr/x.md', 'src/NewContext/Domain/X.cs', 'CLAUDE.md.bak', 'docsx/a.md']) {
  test(`${file}_has_no_owner_and_forces_a_full_run_that_names_it`, () => {
    expectFull(select(changed([file, adr])), new RegExp(`^${file.replaceAll('.', '\\.')} has no known owner`));
  });
}

// ---- a diff that cannot be read ----

test('An_empty_diff_is_full', () => {
  expectFull(select(changed()), /empty/);
});

for (const [name, base] of [
  ['An_all_zero_base', '0'.repeat(40)],
  ['No_base', ''],
  ['An_unreachable_base', '1'.repeat(40)],
  ['A_base_that_looks_like_an_option', '--output=x'],
]) {
  test(`${name}_is_full`, () => {
    expectFull(select({ ...changed([adr]), base }), /base commit/);
  });
}

test('An_unreadable_head_is_full', () => {
  expectFull(select({ ...changed([adr]), head: '1'.repeat(40) }), /head commit/);
});

test('A_reference_the_graph_cannot_follow_is_full', () => {
  const file = projectPath('Automation.Domain');
  const change = (directory) => write(directory, file, miniatureTree()[file].replace('Shared.Kernel\\', '$(Kernel)\\'));
  expectFull(select(changed(change)), /project graph cannot be read/);
});

// ---- the command ----

const options = (diff) => ['--event', diff.event, '--base-ref', diff.baseRef, '--head-ref', 'feat/x', '--base', diff.base, '--head', diff.head, '--merged', diff.head];

function runCli(diff, { args = options(diff), pathPrefix } = {}) {
  const output = path.join(diff.cwd, 'github-output');
  const summary = path.join(diff.cwd, 'github-summary');
  writeFileSync(output, '');
  writeFileSync(summary, '');
  const result = spawnSync(process.execPath, [script, ...args, '--github-output', output, '--summary', summary], {
    cwd: diff.cwd,
    encoding: 'utf8',
    env: { ...process.env, PATH: pathPrefix ? `${pathPrefix}${path.delimiter}${process.env.PATH}` : process.env.PATH },
  });
  const lines = readFileSync(output, 'utf8').split('\n').filter(Boolean);
  // GitHub keeps the last value written for a key.
  return { status: result.status, stdout: result.stdout, stderr: result.stderr, lines, outputs: Object.fromEntries(lines.map((line) => [line.slice(0, line.indexOf('=')), line.slice(line.indexOf('=') + 1)])), summary: readFileSync(summary, 'utf8') };
}

test('The_command_writes_a_full_run_before_it_reads_anything', () => {
  const { status, lines, outputs } = runCli(changed([adr]));
  assert.equal(status, 0);
  assert.equal(lines[0], 'mode=full');
  assert.equal(outputs.mode, 'selective');
  assert.equal(JSON.parse(outputs.selection).paths.length, 1);
});

test('A_git_that_crashes_leaves_a_full_run_behind', () => {
  const directory = mkdtempSync(path.join(tmpdir(), 'ci-select-stub-'));
  writeFileSync(path.join(directory, 'git'), '#!/bin/sh\nexit 139\n');
  chmodSync(path.join(directory, 'git'), 0o755);
  const { status, outputs } = runCli(changed([adr]), { pathPrefix: directory });
  assert.equal(status, 0);
  assert.equal(outputs.mode, 'full');
});

test('A_selection_too_large_to_hand_over_is_full_and_keeps_its_paths_in_the_summary', () => {
  const files = Array.from({ length: 4200 }, (_, index) => `docs/${'x'.repeat(200)}/${index}.md`);
  const { outputs, summary } = runCli(changed(files));
  assert.equal(outputs.mode, 'full');
  assert.match(outputs.reason, /too large/);
  assert.ok(outputs.selection.length < 1000);
  assert.ok(summary.includes(files[0]));
});

test('A_file_name_cannot_add_an_output_or_a_summary_line', () => {
  const forged = 'forged\nmode=selective\n::notice::x';
  const { lines, summary } = runCli(changed([forged]));
  assert.ok(!lines.includes('mode=selective'), lines.join('\n'));
  assert.doesNotMatch(summary, /^(mode=|::)/m);
});

test('Run_by_hand_it_prints_the_summary', () => {
  const { cwd, base } = changed(['src/Automation/Domain/New.cs']);
  const result = spawnSync(process.execPath, [script, '--base', base], { cwd, encoding: 'utf8' });
  assert.match(result.stdout, /^## CI selection: selective$/m);
  assert.match(result.stdout, /`src\/Automation\/Domain\/New\.cs`: SmartSentinelEye\.Automation\.Domain/);
});

test('A_list_of_paths_can_be_tried_against_the_current_commit', () => {
  const { directory } = createRepository();
  const list = path.join(mkdtempSync(path.join(tmpdir(), 'ci-select-paths-')), 'paths.txt');
  writeFileSync(list, 'src/Identity/Api/Planned.cs\n');
  const result = spawnSync(process.execPath, [script, '--paths-from', list, '--json', '-'], { cwd: directory, encoding: 'utf8' });
  assert.deepEqual(JSON.parse(result.stdout).paths, [{ path: 'src/Identity/Api/Planned.cs', owner: { kind: 'dotnet', projects: [projectPath('Identity.Api')] } }]);
});

test('An_unknown_option_is_an_error', () => {
  const result = spawnSync(process.execPath, [script, '--bse', 'x'], { cwd: createRepository().directory, encoding: 'utf8' });
  assert.notEqual(result.status, 0);
});

// ---- the project graph ----

const violationsAfter = (file, change) => {
  const files = miniatureTree();
  files[file] = change(files[file] ?? '');
  const { directory } = createRepository(files);
  return findGraphViolations(openRevision(directory, 'HEAD'));
};

test('The_miniature_tree_breaks_no_condition', () => {
  assert.deepEqual(violationsAfter('CLAUDE.md', (text) => text), []);
});

const domain = projectPath('Automation.Domain');
for (const [name, file, change, expected] of [
  ['an_import', domain, (text) => text.replace('<ItemGroup>', '<Import Project="x.props" /><ItemGroup>'), /imports another file/],
  ['a_condition_on_the_reference', domain, (text) => text.replace('<ProjectReference ', `<ProjectReference Condition="'$(A)' == ''" `), /conditional/],
  ['a_condition_on_the_group', domain, (text) => text.replace('<ItemGroup>', `<ItemGroup Condition="'$(A)' == ''">`), /conditional/],
  ['a_wildcard', domain, (text) => text.replace('SmartSentinelEye.Shared.Kernel.csproj', '*.csproj'), /computes the reference/],
  ['a_reference_to_nothing', domain, (text) => text.replace('Shared.Kernel.csproj', 'Gone.csproj'), /does not exist/],
  ['a_source_file_from_outside_the_project', domain, (text) => text.replace('<ItemGroup>', '<ItemGroup><Compile Include="..\\..\\..\\docs\\Shared.cs" />'), /takes a file from outside its folder/],
  ['a_reference_in_the_build_props', 'Directory.Build.props', () => '<Project><ItemGroup><ProjectReference Include="x" /></ItemGroup></Project>', /adds ProjectReferences/],
  ['a_project_in_the_solution_that_is_gone', 'SmartSentinelEye.slnx', (text) => text.replace('</Solution>', '  <Project Path="tests/Gone/Gone.csproj" />\n</Solution>'), /tests\/Gone\/Gone\.csproj is in SmartSentinelEye\.slnx but does not exist/],
  ['a_project_outside_the_solution', 'SmartSentinelEye.slnx', (text) => text.replace(`  <Project Path="${domain}" />\n`, ''), /is not in SmartSentinelEye\.slnx/],
]) {
  test(`The_graph_check_catches_${name}`, () => {
    const violations = violationsAfter(file, change);
    assert.ok(violations.some((violation) => expected.test(violation)), violations.join('\n') || 'no violation');
  });
}

const real = openRevision(repositoryRoot, 'HEAD');

test('Every_project_file_of_this_repository_can_be_read_as_text', () => {
  assert.deepEqual(findGraphViolations(real), []);
  assert.ok(projectGraph(real).size >= 70);
});

test('The_scripts_the_real_workflow_runs_are_found', () => {
  const found = workflowScripts(real);
  for (const name of ['coverage-check.ps1', 'coverage-gate.mjs', 'coverage-thresholds.json', 'wait-for-e2e-stack.sh', 'scrub-playwright-artifacts.mjs', 'summarise-e2e-retries.mjs', 'render-leg-summary.mjs', 'render-leg-gate-report.mjs', 'ci-verdict.mjs', 'e2e-shard-plan.mjs']) {
    assert.ok(found.has(`scripts/${name}`), `${name} is run by ci.yml and was not found`);
  }
});

function verifyAgainst(answer) {
  const { directory } = createRepository();
  const stub = mkdtempSync(path.join(tmpdir(), 'ci-select-dotnet-'));
  writeFileSync(path.join(directory, 'answers.json'), JSON.stringify(answer(Object.fromEntries(projectGraph(openRevision(directory, 'HEAD'))))));
  writeFileSync(
    path.join(stub, 'dotnet'),
    `#!${process.execPath}
const path = require('node:path');
const project = process.argv[3];
const references = JSON.parse(require('node:fs').readFileSync('answers.json', 'utf8'))[project];
const Identity = (to) => path.posix.relative(path.posix.dirname(project), to).replaceAll('/', '\\\\');
console.log(JSON.stringify({ Items: { ProjectReference: references.map((to) => ({ Identity: Identity(to) })) } }));
`,
  );
  chmodSync(path.join(stub, 'dotnet'), 0o755);
  return spawnSync(process.execPath, [script, 'graph', '--verify-msbuild'], { cwd: directory, encoding: 'utf8', env: { ...process.env, PATH: `${stub}${path.delimiter}${process.env.PATH}` } });
}

test('A_graph_that_equals_MSBuilds_passes', () => {
  const { status, stdout } = verifyAgainst((graph) => graph);
  assert.equal(status, 0);
  assert.match(stdout, /0 differ/);
});

test('A_reference_only_MSBuild_knows_fails_and_names_the_project', () => {
  const { status, stderr } = verifyAgainst((graph) => ({ ...graph, [domain]: [...graph[domain], projectPath('Identity.Api')] }));
  assert.equal(status, 1);
  assert.ok(stderr.includes(domain) && stderr.includes(projectPath('Identity.Api')), stderr);
});

// ---- the composed selection ----

const outputNames = ['mode', 'reason', 'selection', 'base', 'frontend', 'integration', 'integration_matrix', 'integration_partition_guard', 'e2e'];

test('A_full_run_expects_every_job', () => {
  const { outputs } = runCli({ ...changed([adr]), event: 'push' });
  assert.deepEqual(Object.keys(outputs).sort(), [...outputNames].sort());
  assert.equal(outputs.frontend, 'all');
  assert.equal(outputs.integration, 'all');
  assert.equal(JSON.parse(outputs.integration_matrix).slice.length, 4);
  assert.equal(outputs.integration_partition_guard, 'true');
  assert.equal(outputs.e2e, 'true');
});

test('The_first_outputs_already_describe_a_complete_full_run', () => {
  const { lines } = runCli(changed([adr]));
  const beforeSelection = Object.fromEntries(lines.slice(0, outputNames.length).map((line) => [line.slice(0, line.indexOf('=')), line.slice(line.indexOf('=') + 1)]));
  assert.deepEqual(Object.keys(beforeSelection).sort(), [...outputNames].sort());
  assert.equal(beforeSelection.mode, 'full');
  assert.equal(beforeSelection.integration, 'all');
  assert.equal(beforeSelection.e2e, 'true');
});

test('A_selective_run_hands_every_job_its_part', () => {
  const { outputs } = runCli(changed(['src/Automation/Domain/New.cs']));
  assert.deepEqual(Object.keys(outputs).sort(), [...outputNames].sort());
  assert.equal(outputs.mode, 'selective');
  assert.equal(outputs.frontend, 'none');
  assert.equal(outputs.integration, 'contexts');
  assert.deepEqual(JSON.parse(outputs.integration_matrix), { slice: [{ name: 'Automation', key: 'contexts', contexts: 'Automation ApiGateway Fixtures Messaging ServiceDefaults' }] });
  assert.equal(outputs.integration_partition_guard, 'false');
  assert.equal(outputs.e2e, 'false');
});

test('The_summary_says_what_runs_and_why', () => {
  const { summary } = runCli(changed(['src/Automation/Api/New.cs', 'apps/kiosk-web/src/new.ts']));
  assert.match(summary, /^- \.NET tests: Architecture\.Tests$/m);
  assert.match(summary, /^- coverage gates: none$/m);
  assert.match(summary, /^- integration: Automation$/m);
  assert.match(summary, /^- frontend: @x\/kiosk-web$/m);
  assert.match(summary, /^- e2e: yes, because of `apps\/kiosk-web\/src\/new\.ts`$/m);
});

test('A_package_name_that_is_not_a_plain_name_is_full', () => {
  const change = (directory) => {
    write(directory, 'apps/kiosk-web/package.json', '{ "name": "x --filter evil" }\n');
  };
  expectFull(select(changed(change)), /not a valid name/);
});

// ---- what the backend job gets ----

function handOver(diff, args = []) {
  const directory = mkdtempSync(path.join(tmpdir(), 'ci-select-handover-'));
  const environment = path.join(directory, 'environment');
  writeFileSync(environment, '');
  const result = spawnSync(process.execPath, [script, ...options(diff), ...args, '--filters', path.join(directory, 'selection'), '--github-env', environment], { cwd: diff.cwd, encoding: 'utf8' });
  assert.equal(result.status, 0, result.stderr);
  const variables = Object.fromEntries(readFileSync(environment, 'utf8').split('\n').filter(Boolean).map((line) => [line.slice(0, line.indexOf('=')), line.slice(line.indexOf('=') + 1)]));
  return { variables, stdout: result.stdout, directory: path.join(directory, 'selection') };
}

const NO_FRONTEND = { FRONTEND_SCOPE: 'none', FRONTEND_FILTERS: 'none', E2E_LINT: 'false', PRETTIER_FILES: 'none' };

test('A_selective_run_hands_backend_filters_and_a_selection_outside_the_checkout', () => {
  const { variables, directory } = handOver(changed(['src/Automation/Domain/New.cs']));
  assert.deepEqual(variables, {
    BUILD_TARGET: path.join(directory, 'build.slnf'),
    FORMAT_TARGET: path.join(directory, 'format.slnf'),
    FIXTURE_LOGIC: 'true',
    COVERAGE_SELECTION: path.join(directory, 'selection.json'),
    ...NO_FRONTEND,
  });
  assert.ok(JSON.parse(readFileSync(variables.BUILD_TARGET, 'utf8')).solution.projects.includes(projectPath('Architecture.Tests')));
  assert.deepEqual(JSON.parse(readFileSync(variables.FORMAT_TARGET, 'utf8')).solution.projects, [projectPath('Automation.Domain')]);
  assert.ok(JSON.parse(readFileSync(variables.COVERAGE_SELECTION, 'utf8')).dotnet.testProjects.includes(projectPath('Automation.Domain.Tests')));
});

test('A_selective_run_hands_frontend_its_packages_and_the_changed_files', () => {
  const { variables, directory } = handOver(changed(['apps/kiosk-web/src/new.ts', 'e2e/new.spec.ts']));
  assert.equal(variables.FRONTEND_SCOPE, 'selected');
  assert.equal(variables.FRONTEND_FILTERS, '--filter @x/kiosk-web');
  assert.equal(variables.E2E_LINT, 'true');
  assert.equal(variables.PRETTIER_FILES, path.join(directory, 'prettier-files'));
  assert.equal(readFileSync(variables.PRETTIER_FILES, 'utf8'), 'apps/kiosk-web/src/new.ts\0e2e/new.spec.ts\0');
});

test('A_selective_run_of_every_package_asks_for_the_whole_frontend_job', () => {
  assert.equal(handOver(changed(['apps/shared/src/new.ts'])).variables.FRONTEND_SCOPE, 'all');
});

test('A_run_without_changed_code_has_nothing_to_format_and_no_fixture_logic', () => {
  const { variables } = handOver(changed([adr]));
  assert.equal(variables.FORMAT_TARGET, 'none');
  assert.equal(variables.FIXTURE_LOGIC, 'false');
});

for (const [name, diff, args] of [
  ['a_push', () => ({ ...changed([adr]), event: 'push' }), []],
  ['asked_for', () => changed([adr]), ['--mode', 'full']],
  ['unreadable', () => ({ ...changed([adr]), base: '' }), []],
]) {
  test(`A_full_run_because_${name}_hands_backend_the_whole_solution`, () => {
    assert.deepEqual(handOver(diff(), args).variables, {
      BUILD_TARGET: 'SmartSentinelEye.slnx',
      FORMAT_TARGET: 'SmartSentinelEye.slnx',
      FIXTURE_LOGIC: 'true',
      COVERAGE_SELECTION: 'none',
      ...NO_FRONTEND,
      FRONTEND_SCOPE: 'all',
    });
  });
}

test('The_commit_the_diff_was_taken_from_is_an_output_that_gives_the_same_selection_again', () => {
  const { directory, base } = createRepository();
  git(directory, 'switch', '-q', '-c', 'feature');
  write(directory, adr, '\n');
  const head = commit(directory);
  git(directory, 'switch', '-q', 'develop');
  write(directory, 'global.json', '{}\n');
  commit(directory);
  const diff = { cwd: directory, base: 'develop', head, event: 'pull_request', baseRef: 'develop' };
  assert.equal(runCli(diff).outputs.base, base);
  assert.deepEqual(select({ ...diff, base }), select(diff));
});

// ---- the cases of the removed classifier ----

for (const [name, ...files] of [
  ['A_specs_only_diff', 'specs/999-x/spec.md'],
  ['Specs_plus_an_adr', 'specs/999-x/spec.md', 'docs/adr/0160-x.md'],
  ['A_claude_md_only_diff', 'CLAUDE.md'],
]) {
  test(`${name}_still_runs_the_architecture_tests`, () => {
    const selection = select(changed(files));
    assert.equal(selection.mode, 'selective');
    assert.ok(selection.dotnet.testProjects.includes(projectPath('Architecture.Tests')));
    assert.equal(selection.frontend.scope, 'none');
    assert.equal(selection.e2e.run, false);
  });
}

test('An_adr_plus_one_source_file_selects_that_project', () => {
  const selection = select(changed(['docs/adr/0160-x.md', 'src/Identity/Domain/New.cs']));
  assert.equal(selection.mode, 'selective');
  assert.ok(selection.dotnet.testProjects.includes(projectPath('Identity.Domain.Tests')));
});

for (const file of ['.specify/scripts/powershell/x.ps1', '.specify/templates/x.md', 'docs/deployment-frontend-env.md', 'docs/adrx.md']) {
  test(`${file}_is_guards_only`, () => {
    const selection = select(changed([file]));
    assert.deepEqual(selection.paths, [{ path: file, owner: { kind: 'guards' } }]);
    assert.equal(selection.frontend.scope, 'none');
    assert.equal(selection.e2e.run, false);
  });
}

test('A_file_named_like_a_workflow_command_is_never_printed_to_the_log', () => {
  for (const file of ['::stop-commands::x', 'src/Automation/Domain/::error::x']) {
    const diff = changed([file]);
    for (const stdout of [runCli(diff).stdout, handOver(diff).stdout]) assert.doesNotMatch(stdout, /^\s*::/m);
  }
});

// ---- this repository, against the reference pull requests of the specification ----

const onThisRepository = (...files) => {
  const list = path.join(mkdtempSync(path.join(tmpdir(), 'ci-select-paths-')), 'paths.txt');
  writeFileSync(list, `${files.join('\n')}\n`);
  return select({ cwd: repositoryRoot, head: 'HEAD', pathsFrom: list });
};
const testNames = ({ dotnet }) => dotnet.testProjects.map((project) => path.posix.basename(path.posix.dirname(project)));
const readers = ['Architecture.Tests', 'OverlayDesigner.Domain.Tests', 'ScenarioSimulator.Tests', 'ServiceDefaults.Tests', 'StreamDistribution.Infrastructure.Tests', 'SystemVariables.Infrastructure.Tests'];

for (const [name, ...files] of [
  ['documents', 'docs/adr/0194-a-pull-request-runs-what-its-diff-reaches-and-develop-runs-everything.md', '.claude/agents/architect.md'],
  ['specifications', 'specs/506-ci-runs-what-the-diff-reaches/quickstart.md'],
]) {
  test(`A_change_to_${name}_runs_only_the_guards`, () => {
    const selection = onThisRepository(...files);
    assert.deepEqual(testNames(selection), readers);
    assert.deepEqual([selection.frontend.scope, selection.integration.scope, selection.e2e.run], ['none', 'none', false]);
  });
}

test('A_change_to_one_domain_runs_its_tests_and_its_integration_folder', () => {
  const selection = onThisRepository('src/CameraCatalog/Domain/Camera/Camera.cs', 'tests/CameraCatalog.Domain.Tests/CameraTests.cs');
  assert.deepEqual(testNames(selection), ['Architecture.Tests', 'CameraCatalog.Application.Tests', 'CameraCatalog.Domain.Tests', 'MigrationRunner.Tests', ...readers.slice(1)]);
  assert.deepEqual(selection.dotnet.coverageScope, ['SmartSentinelEye.CameraCatalog.Application', 'SmartSentinelEye.CameraCatalog.Domain']);
  assert.deepEqual(selection.integration.contexts, ['CameraCatalog']);
  assert.deepEqual([selection.frontend.scope, selection.e2e.run], ['none', false]);
});

test('A_change_to_one_api_also_runs_the_browser_tests', () => {
  const selection = onThisRepository('src/LayoutComposition/Api/Program.cs');
  assert.deepEqual(selection.integration.contexts, ['LayoutComposition']);
  assert.deepEqual(selection.e2e, { run: true, trigger: 'src/LayoutComposition/Api/Program.cs' });
  assert.equal(selection.frontend.scope, 'none');
});

test('A_change_to_one_app_runs_that_app_and_the_browser_tests', () => {
  const selection = onThisRepository('apps/management-web/src/App.tsx');
  assert.deepEqual(selection.frontend.packages, ['@smart-sentinel-eye/management-web', '@smart-sentinel-eye/shared']);
  assert.deepEqual([selection.integration.scope, selection.e2e.run], ['none', true]);
});

test('The_colour_rule_the_frontend_repeats_selects_the_frontend_test_that_compares_them', () => {
  const selection = onThisRepository('src/OverlayDesigner/Domain/Overlay/OverlayColor.cs');
  assert.deepEqual(selection.frontend.packages, ['@smart-sentinel-eye/shared']);
});

test('A_change_to_the_package_versions_runs_everything', () => {
  expectFull(onThisRepository('Directory.Packages.props'), /^Directory\.Packages\.props /);
});

test('A_new_file_at_the_root_runs_everything', () => {
  expectFull(onThisRepository('something-new.toml'), /^something-new\.toml has no known owner/);
});
