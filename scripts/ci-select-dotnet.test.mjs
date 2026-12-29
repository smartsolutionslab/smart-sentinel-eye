import assert from 'node:assert/strict';
import { mkdtempSync, readFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { changed, createRepository, git, miniatureTree, projectPath, write } from './ci-select-test-tree.mjs';
import { openRevision, projectGraph } from './ci-select-revision.mjs';
import { describeDiff } from './ci-select.mjs';
import { gatedAssemblies, repositoryReaders, selectDotnet, writeFilters } from './ci-select-dotnet.mjs';

const repositoryRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const real = openRevision(repositoryRoot, 'HEAD');
const paths = (...names) => names.map(projectPath).sort();
const assemblies = (...names) => names.map((name) => `SmartSentinelEye.${name}`).sort();
const selected = (change, files) => selectDotnet(describeDiff(changed(change, files)));

test('A_docs_change_runs_only_the_architecture_tests', () => {
  const dotnet = selected(['docs/adr/0002-new.md']);
  assert.deepEqual(dotnet.testProjects, paths('Architecture.Tests'));
  assert.deepEqual(dotnet.coverageScope, []);
  assert.equal(dotnet.fixtureLogic, false);
});

test('A_domain_change_runs_every_test_project_that_reaches_it', () => {
  const dotnet = selected(['src/Automation/Domain/New.cs']);
  assert.deepEqual(dotnet.testProjects, paths('Architecture.Tests', 'Automation.Application.Tests', 'Automation.Domain.Tests'));
  assert.deepEqual(dotnet.coverageScope, assemblies('Automation.Application', 'Automation.Domain'));
  assert.equal(dotnet.fixtureLogic, true);
});

test('A_change_at_the_top_gates_no_assembly_below_it', () => {
  const dotnet = selected(['src/Automation/Api/New.cs']);
  assert.deepEqual(dotnet.testProjects, paths('Architecture.Tests'));
  assert.deepEqual(dotnet.coverageScope, []);
});

test('A_gated_assembly_brings_every_test_project_that_can_cover_it', () => {
  const dotnet = selected(['src/Automation/Application/New.cs']);
  assert.deepEqual(dotnet.coverageScope, assemblies('Automation.Application'));
  const domainOnly = selected(['tests/Automation.Domain.Tests/New.cs']);
  assert.deepEqual(domainOnly.coverageScope, assemblies('Automation.Domain'));
  assert.deepEqual(domainOnly.testProjects, paths('Architecture.Tests', 'Automation.Application.Tests', 'Automation.Domain.Tests'));
});

test('A_changed_test_project_does_not_gate_the_other_assemblies_it_loads', () => {
  const { coverageScope } = selected(['tests/Automation.Domain.Tests/New.cs']);
  assert.ok(!coverageScope.includes('SmartSentinelEye.Shared.Kernel'));
});

test('The_kernel_reaches_everything', () => {
  const dotnet = selected(['src/Shared.Kernel/New.cs']);
  assert.equal(dotnet.testProjects.length, 8);
  assert.equal(dotnet.coverageScope.length, 7);
});

test('What_referenced_a_deleted_project_is_selected_from_the_base', () => {
  const dotnet = selected((directory) => {
    git(directory, 'rm', '-q', '-r', 'src/Automation/Domain');
    const files = miniatureTree();
    write(directory, 'SmartSentinelEye.slnx', files['SmartSentinelEye.slnx']);
    const application = projectPath('Automation.Application');
    write(directory, application, files[application].replace(/ {4}<ProjectReference.*\n/, ''));
    const tests = projectPath('Automation.Domain.Tests');
    write(directory, tests, files[tests].replace(/ {4}<ProjectReference.*\n/, ''));
  });
  assert.ok(dotnet.testProjects.includes(projectPath('Automation.Application.Tests')));
  assert.ok(dotnet.testProjects.includes(projectPath('Automation.Domain.Tests')));
});

test('A_deleted_test_project_is_not_asked_to_run', () => {
  const dotnet = selected((directory) => {
    git(directory, 'rm', '-q', '-r', 'tests/Automation.Domain.Tests');
  });
  assert.ok(!dotnet.testProjects.includes(projectPath('Automation.Domain.Tests')));
});

test('A_change_to_the_integration_tests_runs_their_docker_free_part', () => {
  const dotnet = selected(['tests/Integration.Tests/Fixtures/New.cs']);
  assert.equal(dotnet.fixtureLogic, true);
  assert.deepEqual(dotnet.testProjects, paths('Architecture.Tests'), 'the integration tests are another job');
});

// ---- test projects that read the repository as files ----

for (const [name, code] of [
  ['the_solution_file', 'var x = "SmartSentinelEye.slnx";'],
  ['the_path_of_its_own_source', 'void F([CallerFilePath] string path = "") {}'],
  ['a_walk_with_GetParent', 'Directory.GetParent(path);'],
  ['a_walk_with_Parent', 'DirectoryInfo? directory = new(x); directory = directory.Parent;'],
  ['the_src_folder', 'Path.Combine(root, "src", "X");'],
  ['the_apps_folder', 'Path.Combine(root, "apps");'],
  ['the_docs_folder', 'Path.Combine(root, "docs");'],
  ['the_deploy_folder', 'Path.Combine(root, "deploy");'],
  ['the_workflows', 'Path.Combine(root, ".github");'],
]) {
  test(`A_test_project_that_uses_${name}_runs_every_time`, () => {
    const files = { ...miniatureTree(), 'tests/Identity.Domain.Tests/Reader.cs': code };
    assert.ok(selected(['CLAUDE.md'], files).testProjects.includes(projectPath('Identity.Domain.Tests')));
  });
}

test('The_readers_in_this_repository_are_these', () => {
  assert.deepEqual(
    repositoryReaders(real).map((project) => path.posix.basename(path.posix.dirname(project))),
    [
      'Architecture.Tests',
      'OverlayDesigner.Domain.Tests',
      'ScenarioSimulator.Tests',
      'ServiceDefaults.Tests',
      'StreamDistribution.Infrastructure.Tests',
      'SystemVariables.Infrastructure.Tests',
    ],
  );
});

test('Every_gated_assembly_of_this_repository_has_a_project_and_a_test_project_that_references_it', () => {
  const graph = projectGraph(real);
  const gated = gatedAssemblies(real);
  assert.equal(gated.length, 20);
  for (const { assembly, project, testProject } of gated) {
    assert.ok(project, `${assembly} has no project`);
    assert.ok(graph.get(testProject)?.includes(project), `${assembly}.Tests does not reference ${assembly}`);
  }
});

// ---- what the build and the format check load ----

function filtersAfter(change) {
  const diff = changed(change);
  const directory = mkdtempSync(path.join(tmpdir(), 'ci-select-filters-'));
  const files = writeFilters({ dotnet: selectDotnet(describeDiff(diff)), root: diff.cwd, directory });
  return Object.fromEntries(Object.entries(files).map(([name, file]) => [name, file && JSON.parse(readFileSync(file, 'utf8')).solution]));
}

test('The_build_filter_names_the_selected_projects_and_the_solution_by_its_full_path', () => {
  const { build } = filtersAfter(['src/Automation/Domain/New.cs']);
  assert.ok(path.isAbsolute(build.path) && build.path.endsWith('/SmartSentinelEye.slnx'));
  assert.deepEqual(build.projects, paths('Architecture.Tests', 'Automation.Application.Tests', 'Automation.Domain.Tests', 'Integration.Tests'));
});

test('The_format_filter_names_the_owners_of_the_changed_code', () => {
  const { format } = filtersAfter(['src/Automation/Domain/New.cs', 'src/Identity/Api/appsettings.json', 'apps/shared/src/a.ts']);
  assert.deepEqual(format.projects, paths('Automation.Domain'));
});

test('A_changed_project_file_is_format_checked_too', () => {
  const { format } = filtersAfter((directory) => {
    const file = projectPath('Automation.Domain');
    write(directory, file, `${miniatureTree()[file]}\n`);
  });
  assert.deepEqual(format.projects, paths('Automation.Domain'));
});

test('Without_changed_code_there_is_no_format_filter', () => {
  assert.equal(filtersAfter(['CLAUDE.md']).format, undefined);
});

test('A_selected_project_outside_the_solution_is_an_error_and_not_a_silent_gap', () => {
  const { directory } = createRepository();
  const revision = openRevision(directory, 'HEAD');
  const without = { ...revision, read: (files) => new Map([...revision.read(files)].map(([file, text]) => [file, file.endsWith('.slnx') ? '' : text])) };
  assert.throws(() => selectDotnet({ paths: [], revisions: [without, without] }), /is not in SmartSentinelEye\.slnx/);
});

test('A_changed_project_that_no_test_reaches_is_still_built', () => {
  const files = miniatureTree();
  const orphan = 'src/Orphan/SmartSentinelEye.Orphan.csproj';
  files[orphan] = '<Project Sdk="Microsoft.NET.Sdk" />\n';
  files['SmartSentinelEye.slnx'] = files['SmartSentinelEye.slnx'].replace('</Solution>', `  <Project Path="${orphan}" />\n</Solution>`);
  const dotnet = selectDotnet(describeDiff(changed(['src/Orphan/Code.cs'], files)));
  assert.ok(dotnet.buildProjects.includes(orphan), dotnet.buildProjects.join(', '));
});
