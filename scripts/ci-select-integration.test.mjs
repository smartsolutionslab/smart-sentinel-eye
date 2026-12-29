import assert from 'node:assert/strict';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { changed, contexts, miniatureTree, createRepository } from './ci-select-test-tree.mjs';
import { openRevision } from './ci-select-revision.mjs';
import { describeDiff } from './ci-select.mjs';
import { WHOLE_SUITE_FOLDERS, contextsOf, everything, findFolderViolations, selectIntegration } from './ci-select-integration.mjs';

const repositoryRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const real = openRevision(repositoryRoot, 'HEAD');
const selected = (change, files) => selectIntegration(describeDiff(changed(change, files)));

test('The_contexts_are_the_folders_with_all_four_layers', () => {
  assert.deepEqual(contextsOf(openRevision(createRepository().directory, 'HEAD')), [...contexts].sort());
  assert.deepEqual(contextsOf(real), ['AuditObservability', 'Automation', 'CameraCatalog', 'EventIngestion', 'Identity', 'LayoutComposition', 'OverlayDesigner', 'StreamDistribution', 'SystemVariables']);
});

for (const file of ['src/CameraCatalog/Domain/New.cs', 'src/CameraCatalog/Api/New.cs', 'tests/Integration.Tests/CameraCatalog/NewTests.cs']) {
  test(`${file}_selects_its_context_on_one_job`, () => {
    const integration = selected([file]);
    assert.equal(integration.scope, 'contexts');
    assert.deepEqual(integration.contexts, ['CameraCatalog']);
    assert.deepEqual(integration.matrix, { slice: [{ name: 'CameraCatalog', key: 'contexts', contexts: 'CameraCatalog ApiGateway Fixtures Messaging ServiceDefaults' }] });
  });
}

test('Two_contexts_still_share_one_job', () => {
  const integration = selected(['src/Identity/Domain/New.cs', 'src/Automation/Domain/New.cs']);
  assert.deepEqual(integration.matrix.slice, [{ name: 'Automation Identity', key: 'contexts', contexts: 'Automation Identity ApiGateway Fixtures Messaging ServiceDefaults' }]);
});

test('Three_contexts_are_the_whole_suite', () => {
  assert.deepEqual(selected(contexts.map((context) => `src/${context}/Domain/New.cs`)), { ...everything(), partitionGuard: false });
});

for (const file of ['src/AppHost/New.cs', 'src/Shared.Kernel/New.cs', 'tests/Integration.Tests/Fixtures/New.cs', 'tests/Integration.Tests/New.cs', 'tests/Integration.Tests/ci-shards/shard-1.filter', 'tests/Integration.Tests/Unheard/New.cs', 'tests/Integration.Tests/Identity/SharedProbe.cs']) {
  test(`${file}_selects_the_whole_suite`, () => {
    assert.equal(selected([file]).scope, 'all');
  });
}

test('The_whole_suite_keeps_the_names_of_its_four_shards', () => {
  assert.deepEqual(
    everything().matrix.slice,
    [1, 2, 3, 4].map((shard) => ({ name: `${shard}/4`, key: `${shard}-of-4`, shard: `${shard}` })),
  );
});

for (const file of ['tests/CameraCatalog.Domain.Tests/New.cs', 'apps/shared/src/new.ts', 'e2e/new.spec.ts', 'playwright.config.ts', 'CLAUDE.md', 'docs/adr/x.md']) {
  test(`${file}_selects_no_integration_test`, () => {
    const integration = selected([file]);
    assert.equal(integration.scope, 'none');
    assert.deepEqual(integration.matrix, { slice: [] });
    assert.equal(integration.partitionGuard, false);
  });
}

test('A_context_without_integration_tests_selects_the_whole_suite', () => {
  const files = miniatureTree();
  delete files['tests/Integration.Tests/Identity/SomeTests.cs'];
  assert.equal(selected(['src/Identity/Domain/New.cs'], files).scope, 'all');
});

test('The_partition_is_checked_whenever_the_integration_tests_change_and_on_every_full_run', () => {
  assert.equal(selected(['tests/Integration.Tests/Identity/NewTests.cs']).partitionGuard, true);
  assert.equal(selected(['src/Identity/Domain/New.cs']).partitionGuard, false);
  assert.equal(everything().partitionGuard, true);
});

// ---- the folders and the namespaces are what the filter goes by ----

test('Every_integration_test_folder_of_this_repository_is_a_context_or_selects_everything', () => {
  assert.deepEqual(findFolderViolations(real), []);
  assert.ok(WHOLE_SUITE_FOLDERS.includes('Fixtures'));
});

const violationsWith = (file, content) => findFolderViolations(openRevision(createRepository({ ...miniatureTree(), [file]: content }).directory, 'HEAD'));

test('A_folder_nobody_knows_is_reported', () => {
  assert.match(violationsWith('tests/Integration.Tests/Unheard/X.cs', '\n').join(), /Unheard/);
});

for (const [name, file, namespace] of [
  ['A_context_test_in_another_namespace', 'tests/Integration.Tests/Identity/X.cs', 'SmartSentinelEye.Integration.Tests.Fixtures'],
  ['A_namespace_that_only_begins_like_the_context', 'tests/Integration.Tests/Identity/X.cs', 'SmartSentinelEye.Integration.Tests.IdentityExtras'],
  ['A_shared_test_in_another_namespace', 'tests/Integration.Tests/ServiceDefaults/X.cs', 'SmartSentinelEye.Integration.Tests.Fixtures'],
  ['A_test_elsewhere_in_a_context_namespace', 'tests/Integration.Tests/Fixtures/X.cs', 'SmartSentinelEye.Integration.Tests.Identity'],
  ['A_context_test_without_a_namespace', 'tests/Integration.Tests/Identity/X.cs', undefined],
]) {
  test(`${name}_is_reported`, () => {
    assert.match(violationsWith(file, namespace ? `namespace ${namespace};\n` : 'class X;\n').join(), /X\.cs/);
  });
}

test('A_child_namespace_belongs_to_its_context', () => {
  assert.deepEqual(violationsWith('tests/Integration.Tests/Identity/Deep/X.cs', 'namespace SmartSentinelEye.Integration.Tests.Identity.Deep;\n'), []);
});

test('A_context_folder_whose_name_is_not_a_plain_name_cannot_reach_a_job', () => {
  const context = 'Bad name';
  const files = new Set(['Domain', 'Application', 'Infrastructure', 'Api'].map((layer) => `src/${context}/${layer}/P.csproj`));
  files.add(`tests/Integration.Tests/${context}/SomeTests.cs`);
  const paths = [{ path: `src/${context}/Domain/New.cs`, owner: { kind: 'dotnet', projects: [] } }];
  assert.throws(() => selectIntegration({ paths, revisions: [{ files }, { files }] }), /not a valid name/);
});
