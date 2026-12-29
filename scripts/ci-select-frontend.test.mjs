import assert from 'node:assert/strict';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { changed, git, miniatureTree, write } from './ci-select-test-tree.mjs';
import { openRevision } from './ci-select-revision.mjs';
import { describeDiff } from './ci-select.mjs';
import { outsideReaders, selectE2e, selectFrontend, workspacePackages } from './ci-select-frontend.mjs';

const repositoryRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const diffOf = (change, files) => describeDiff(changed(change, files));
const frontend = (change, files) => selectFrontend(diffOf(change, files));

const threeApps = () => ({
  ...miniatureTree(),
  'apps/management-web/package.json': '{ "name": "@x/management-web", "devDependencies": { "@x/shared": "workspace:*" } }\n',
  'apps/lonely/package.json': '{ "name": "@x/lonely" }\n',
});

test('A_change_to_one_app_checks_that_app_alone', () => {
  const { scope, packages, e2eLint } = frontend(['apps/kiosk-web/src/new.ts']);
  assert.equal(scope, 'selected');
  assert.deepEqual(packages, ['@x/kiosk-web']);
  assert.equal(e2eLint, false);
});

test('A_change_to_a_shared_package_checks_everything_that_depends_on_it', () => {
  const { scope, packages } = frontend(['apps/shared/src/new.ts'], threeApps());
  assert.equal(scope, 'selected');
  assert.deepEqual(packages, ['@x/kiosk-web', '@x/management-web', '@x/shared']);
});

test('When_every_package_is_reached_the_whole_frontend_job_runs', () => {
  assert.equal(frontend(['apps/shared/src/new.ts']).scope, 'all');
});

test('A_dependency_the_branch_removed_still_counts', () => {
  const { packages } = frontend((directory) => {
    write(directory, 'apps/kiosk-web/package.json', '{ "name": "@x/kiosk-web" }\n');
    write(directory, 'apps/shared/src/new.ts', '\n');
  }, threeApps());
  assert.ok(packages.includes('@x/kiosk-web'));
});

test('A_deleted_package_is_not_asked_for_but_its_dependents_are', () => {
  const { packages } = frontend((directory) => {
    git(directory, 'rm', '-q', '-r', 'apps/shared');
  }, threeApps());
  assert.deepEqual(packages, ['@x/kiosk-web', '@x/management-web']);
});

test('No_frontend_path_needs_no_frontend_job', () => {
  assert.deepEqual(frontend(['src/Automation/Domain/New.cs', 'CLAUDE.md']), { scope: 'none', packages: [], e2eLint: false, prettierFiles: [] });
});

for (const file of ['e2e/new.spec.ts', 'playwright.config.ts']) {
  test(`${file}_runs_the_e2e_lint_without_any_package`, () => {
    const { scope, packages, e2eLint, prettierFiles } = frontend([file]);
    assert.equal(scope, 'selected');
    assert.deepEqual(packages, []);
    assert.equal(e2eLint, true);
    assert.deepEqual(prettierFiles, [file]);
  });
}

test('A_deleted_e2e_file_still_has_the_rest_linted_and_typechecked', () => {
  const { scope, e2eLint, prettierFiles } = frontend((directory) => {
    git(directory, 'rm', '-q', 'e2e/a.spec.ts');
  });
  assert.deepEqual({ scope, e2eLint, prettierFiles }, { scope: 'selected', e2eLint: true, prettierFiles: [] });
});

test('Prettier_gets_the_changed_files_of_its_scope_that_still_exist', () => {
  const { prettierFiles } = frontend((directory) => {
    git(directory, 'rm', '-q', 'apps/kiosk-web/src/a.ts');
    for (const file of ['apps/kiosk-web/src/b.css', 'apps/kiosk-web/public/c.png', 'src/Automation/Domain/d.json']) write(directory, file, '\n');
  });
  assert.deepEqual(prettierFiles, ['apps/kiosk-web/src/b.css']);
});

test('The_five_packages_of_this_repository_are_read_with_their_dependencies', () => {
  const packages = workspacePackages(openRevision(repositoryRoot, 'HEAD'));
  assert.equal(packages.size, 5);
  const shared = '@smart-sentinel-eye/shared';
  for (const [name, { dependencies }] of packages) assert.deepEqual(dependencies, name === shared ? [] : [shared], name);
});

// ---- tests that read files outside their package ----

const readerTest = (body) => ({ ...threeApps(), 'apps/shared/src/api/reader.test.ts': body });

for (const [name, body] of [
  ['one_segment_at_a_time', "path.resolve(here, '..', '..', '..', '..', 'src/Automation/Domain/Code.cs');"],
  ['over_several_lines', "path.resolve(\n  here,\n  '..',\n  '..',\n  '..',\n  '..',\n  'src/Automation/Domain/Code.cs',\n);"],
  ['in_one_string', "new URL('../../../../src/Automation/Domain/Code.cs', import.meta.url);"],
]) {
  test(`A_backend_file_a_frontend_test_reads_${name}_selects_its_package`, () => {
    const { packages } = frontend(['src/Automation/Domain/New.cs'], readerTest(body));
    assert.deepEqual(packages, ['@x/shared']);
    assert.equal(frontend(['src/Identity/Domain/New.cs'], readerTest(body)).scope, 'none');
  });
}

test('A_test_that_scans_every_app_runs_when_any_app_changes', () => {
  const { packages } = frontend(['apps/kiosk-web/src/new.ts'], readerTest("const appsRoot = path.resolve(here, '..', '..', '..');"));
  assert.deepEqual(packages, ['@x/kiosk-web', '@x/shared']);
});

test('A_test_that_walks_to_the_root_and_names_nothing_runs_every_time', () => {
  assert.deepEqual(frontend(['CLAUDE.md'], readerTest("const root = path.resolve(here, '..', '..', '..', '..');")).packages, ['@x/shared']);
});

test('A_test_that_names_a_folder_and_also_reads_elsewhere_runs_every_time', () => {
  const body = "path.resolve(here, '..', '..', '..', '..', 'src/Automation/Domain/Code.cs'); path.resolve(here, '..', '..', '..', '..', 'docs/colours.json');";
  assert.deepEqual(frontend(['docs/colours.json'], readerTest(body)).packages, ['@x/shared']);
});

test('A_test_that_stays_in_its_package_reads_nothing_outside', () => {
  assert.equal(frontend(['src/Automation/Domain/New.cs'], readerTest("import '../../test/x'; 'src/Automation';")).scope, 'none');
});

test('The_frontend_tests_of_this_repository_that_read_outside_their_package_are_these', () => {
  assert.deepEqual(
    outsideReaders(openRevision(repositoryRoot, 'HEAD')).map(({ file, reads }) => `${file}: ${reads.join(', ')}`).sort(),
    [
      'apps/shared/src/api/overlays.colourCap.test.ts: src/OverlayDesigner/',
      'apps/shared/src/api/overlays.schema.test.ts: src/OverlayDesigner/',
      'apps/shared/src/ui/composites/textLegibility.test.ts: tests/OverlayDesigner.Domain.Tests/',
      'apps/shared/src/ui/fonts/fonts.test.ts: apps/',
    ],
  );
});

// `outsideReaders` finds a climb written in one piece in a test. A file listed here climbs in another way, and was
// checked by hand to stay inside its package or apps/shared. If your file fails this test, check that too; if it reads
// anything else, let `outsideReaders` find it.
test('Every_other_frontend_file_that_climbs_and_reads_files_was_checked_by_hand', () => {
  const revision = openRevision(repositoryRoot, 'HEAD');
  const found = new Set(outsideReaders(revision).map(({ file }) => file));
  const sources = [...revision.files].filter((file) => /^apps\/.*\.[cm]?[jt]sx?$/.test(file));
  const climbing = [...revision.read(sources)]
    .filter(([, text]) => /node:fs|from 'fs'|fileURLToPath|import\.meta\.(url|dirname|glob)|process\.cwd|__dirname/.test(text))
    .filter(([, text]) => text.split('\n').some((line) => /['"`!]\.\.(['"`]|\/)/.test(line) && !/^\s*(import|export|\} from|\/\/|\*)|vi\.mock|importActual/.test(line)))
    .map(([file]) => file);
  assert.deepEqual(climbing.filter((file) => !found.has(file)).sort(), [
    'apps/kiosk-web/src/styles/fonts.build.test.ts',
    'apps/kiosk-web/src/styles/tokens.build.test.ts',
    'apps/management-cameras/vite.config.ts',
    'apps/management-event-ingestion/vite.config.ts',
    'apps/management-web/src/styles/fonts.build.test.ts',
    'apps/management-web/src/styles/tokens.build.test.ts',
    'apps/management-web/vite.config.ts',
    'apps/shared/src/build/sharedSingletons.ts',
  ]);
});

// ---- e2e ----

for (const file of ['src/Automation/Domain/New.cs', 'src/Automation/Application/New.cs', 'tests/Automation.Domain.Tests/New.cs', 'tests/Integration.Tests/Fixtures/New.cs', 'docs/adr/x.md', 'scripts/not-run.mjs']) {
  test(`${file}_cannot_reach_the_browser`, () => {
    assert.deepEqual(selectE2e(diffOf([file])), { run: false });
  });
}

test('The_scenario_simulator_cannot_reach_the_browser', () => {
  const file = 'src/ScenarioSimulator/SmartSentinelEye.ScenarioSimulator.csproj';
  const files = miniatureTree();
  files[file] = '<Project Sdk="Microsoft.NET.Sdk" />\n';
  files['SmartSentinelEye.slnx'] = files['SmartSentinelEye.slnx'].replace('</Solution>', `  <Project Path="${file}" />\n</Solution>`);
  assert.deepEqual(selectE2e(diffOf(['src/ScenarioSimulator/New.cs'], files)), { run: false });
});

for (const file of ['apps/shared/src/new.ts', 'e2e/new.spec.ts', 'playwright.config.ts', 'src/Automation/Api/New.cs', 'src/Automation/Infrastructure/New.cs', 'src/AppHost/Realms/x.json', 'src/Shared.Kernel/New.cs']) {
  test(`${file}_runs_e2e_and_is_named_as_the_trigger`, () => {
    assert.deepEqual(selectE2e(diffOf(['CLAUDE.md', file])), { run: true, trigger: file });
  });
}

test('A_Domain_folder_outside_a_context_runs_e2e', () => {
  const file = 'src/Odd/Domain/SmartSentinelEye.Odd.Domain.csproj';
  const files = miniatureTree();
  files[file] = '<Project Sdk="Microsoft.NET.Sdk" />\n';
  files['SmartSentinelEye.slnx'] = files['SmartSentinelEye.slnx'].replace('</Solution>', `  <Project Path="${file}" />\n</Solution>`);
  assert.equal(selectE2e(diffOf(['src/Odd/Domain/New.cs'], files)).run, true);
});
