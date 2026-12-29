// Which frontend packages a diff reaches, and whether a browser could notice it.

import { inFormatScope } from './repository-scope.mjs';
import { contextsOf } from './ci-select-integration.mjs';
import { requireValidNames } from './ci-select-revision.mjs';

const MANIFEST = /^apps\/[^/]+\/package\.json$/;
const isE2eFile = (file) => file.startsWith('e2e/') || file === 'playwright.config.ts';

export function workspacePackages(revision) {
  const manifests = revision.read([...revision.files].filter((file) => MANIFEST.test(file)));
  return new Map(
    [...manifests].map(([file, text]) => {
      const { name, dependencies, devDependencies, peerDependencies } = JSON.parse(text);
      const inWorkspace = Object.entries({ ...dependencies, ...devDependencies, ...peerDependencies }).filter(([, version]) => version.startsWith('workspace:'));
      return [name, { directory: file.slice(0, -'/package.json'.length), dependencies: inWorkspace.map(([dependency]) => dependency) }];
    }),
  );
}

// Tests that climb out of their package read files no workspace dependency mentions: a rule
// repeated in C#, or the sources of every app.
export function outsideReaders(revision) {
  const packages = [...workspacePackages(revision)];
  const tests = [...revision.files].filter((file) => /^apps\/.*\.test\.tsx?$/.test(file));
  return [...revision.read(tests)].flatMap(([file, text]) => {
    const [name, { directory }] = packages.find(([, candidate]) => file.startsWith(`${candidate.directory}/`)) ?? [undefined, {}];
    if (!name) return [];
    const depth = file.slice(directory.length + 1).split('/').length - 1;
    const climbs = [...text.matchAll(/(?:(['"])\.\.\1\s*,?\s*)+|(?:\.\.\/)+/g)].map(([chain]) => chain.match(/\.\./g).length);
    const above = Math.max(0, ...climbs) - depth;
    if (above <= 0) return [];
    if (above === 1) return [{ file, name, reads: ['apps/'] }];
    const named = [...text.matchAll(/(?<=['"/])(?:src|tests)\/[A-Z][\w.]*\//g)].map(([folder]) => folder);
    return [{ file, name, reads: named.length > 0 ? [...new Set(named)] : [''] }];
  });
}

export function selectFrontend({ paths, revisions }) {
  const [, head] = revisions;
  const byRevision = revisions.map(workspacePackages);
  const declared = byRevision.flatMap((packages) => [...packages]);
  const changedDirectories = new Set(paths.map(({ owner }) => owner.directory).filter(Boolean));

  const reached = new Set(declared.filter(([, { directory }]) => changedDirectories.has(directory)).map(([name]) => name));
  for (const changed of reached) {
    for (const [name, { dependencies }] of declared) if (dependencies.includes(changed)) reached.add(name);
  }

  for (const { name, reads } of outsideReaders(head)) {
    if (paths.some(({ path: file }) => reads.some((folder) => file.startsWith(folder)))) reached.add(name);
  }

  const [, existing] = byRevision;
  const packages = requireValidNames([...reached].filter((name) => existing.has(name)).sort());
  const e2eLint = paths.some(({ path: file }) => isE2eFile(file));
  const prettierFiles = paths.map(({ path: file }) => file).filter((file) => inFormatScope(file) && head.files.has(file));

  let scope = 'none';
  if (packages.length > 0 || e2eLint || prettierFiles.length > 0) scope = 'selected';
  if (packages.length > 0 && packages.length === existing.size) scope = 'all';
  return { scope, packages, e2eLint, prettierFiles };
}

export function selectE2e({ paths, revisions }) {
  const contexts = new Set(revisions.flatMap(contextsOf));
  const unreachable = ({ path: file, owner }) => {
    if (owner.kind === 'guards' || file.startsWith('tests/') || file.startsWith('src/ScenarioSimulator/')) return true;
    const [root, context, layer] = file.split('/');
    return root === 'src' && contexts.has(context) && (layer === 'Domain' || layer === 'Application');
  };
  const trigger = paths.find((entry) => !unreachable(entry));
  return trigger ? { run: true, trigger: trigger.path } : { run: false };
}

// What classify-ci-diff.sh calls `full`, for the step in which only the .NET side is selective.
const OLD_BACKEND_ROOTS = ['specs/', 'docs/adr/', 'docs/runbooks/', 'docs/design/', '.specify/memory/', '.claude/'];

export const reachesOldFullBucket = (paths) => paths.some(({ path: file }) => file !== 'CLAUDE.md' && !OLD_BACKEND_ROOTS.some((root) => file.startsWith(root)));
