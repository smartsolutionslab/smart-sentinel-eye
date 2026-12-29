// Which integration tests a diff reaches: one or two contexts on one job, or the whole suite on four.

import { requireValidNames } from './ci-select-revision.mjs';

const SUITE = 'tests/Integration.Tests/';
const NAMESPACE = 'SmartSentinelEye.Integration.Tests';
const LAYERS = ['Domain', 'Application', 'Infrastructure', 'Api'];
const SHARDS = 4;
const MOST_CONTEXTS_ON_ONE_JOB = 2;

export const WHOLE_SUITE_FOLDERS = ['ApiGateway', 'AppHostComposition', 'Builders', 'Fixtures', 'Messaging', 'ServiceDefaults', 'ci-shards'];

// These folders test endpoints and logs of single contexts, so they run beside every context.
const WITH_EVERY_CONTEXT = ['ApiGateway', 'Fixtures', 'Messaging', 'ServiceDefaults'];

export const everything = () => ({
  scope: 'all',
  contexts: [],
  matrix: { slice: Array.from({ length: SHARDS }, (_, index) => ({ name: `${index + 1}/${SHARDS}`, key: `${index + 1}-of-${SHARDS}`, shard: `${index + 1}` })) },
  partitionGuard: true,
});

export function contextsOf(revision) {
  const layers = new Map();
  for (const file of revision.files) {
    const [, context, layer] = /^src\/([^/]+)\/([^/]+)\/[^/]+\.csproj$/.exec(file) ?? [];
    if (context) layers.set(context, new Set([...(layers.get(context) ?? []), layer]));
  }
  return [...layers].filter(([, found]) => LAYERS.every((layer) => found.has(layer))).map(([context]) => context).sort();
}

const suiteFolderOf = (file) => (file.startsWith(SUITE) ? /^[^/]+(?=\/)/.exec(file.slice(SUITE.length))?.[0] : undefined);

// `undefined` for a path that says nothing about integration, a context name, or 'all'.
function reachedBy({ path: file, owner }, contexts) {
  if (owner.kind !== 'dotnet') return undefined;
  if (file.startsWith('tests/') && !file.startsWith(SUITE)) return undefined;
  // A helper in a context's folder may serve tests of other contexts.
  if (file.startsWith(SUITE) && !file.endsWith('Tests.cs')) return 'all';
  const folder = file.startsWith(SUITE) ? suiteFolderOf(file) : file.split('/')[1];
  return contexts.has(folder) ? folder : 'all';
}

export function selectIntegration({ paths, revisions }) {
  const [, head] = revisions;
  const contexts = new Set(contextsOf(head));
  const reached = new Set(paths.map((entry) => reachedBy(entry, contexts)).filter((name) => name !== undefined));
  const partitionGuard = paths.some(({ path: file }) => file.startsWith(SUITE));
  if (reached.size === 0) return { scope: 'none', contexts: [], matrix: { slice: [] }, partitionGuard };

  const withoutTests = [...reached].some((context) => ![...head.files].some((file) => file.startsWith(`${SUITE}${context}/`)));
  if (reached.has('all') || withoutTests || reached.size > MOST_CONTEXTS_ON_ONE_JOB) return { ...everything(), partitionGuard };

  // A folder name from the diff ends up in a job name and a test filter.
  const selected = requireValidNames([...reached].sort());
  const name = selected.join(' ');
  return { scope: 'contexts', contexts: selected, matrix: { slice: [{ name, key: 'contexts', contexts: `${name} ${WITH_EVERY_CONTEXT.join(' ')}` }] }, partitionGuard };
}

// A context is run by its namespace, so the namespace has to say the same as the folder.
export function findFolderViolations(revision) {
  const contexts = new Set([...contextsOf(revision), ...WITH_EVERY_CONTEXT]);
  const sources = [...revision.files].filter((file) => file.startsWith(SUITE));
  const violations = [...new Set(sources.map(suiteFolderOf))]
    .filter((folder) => folder !== undefined && !contexts.has(folder) && !WHOLE_SUITE_FOLDERS.includes(folder))
    .map((folder) => `${SUITE}${folder} is neither a context nor in WHOLE_SUITE_FOLDERS`);

  for (const [file, text] of revision.read(sources.filter((source) => source.endsWith('.cs')))) {
    const folder = suiteFolderOf(file);
    const namespace = /^namespace\s+([\w.]+)/m.exec(text)?.[1] ?? '';
    const expected = contexts.has(folder) ? folder : undefined;
    const declared = namespace.startsWith(`${NAMESPACE}.`) ? namespace.slice(NAMESPACE.length + 1).split('.')[0] : undefined;
    if (expected ? declared !== expected : contexts.has(declared)) violations.push(`${file} declares ${namespace || 'no namespace'}`);
  }
  return violations;
}
