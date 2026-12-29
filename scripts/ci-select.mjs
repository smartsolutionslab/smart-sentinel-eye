#!/usr/bin/env node
// What a CI run has to test for its diff (ADR-0194). Any doubt gives a full run with the reason named.
//
//   node scripts/ci-select.mjs --event <event> --base-ref <ref> --base <ref> --head <sha>
//       [--merged <sha>] [--mode auto|full] [--github-output <file>] [--summary <file>] [--json <file|->]
//       [--filters <directory> --github-env <file>]
//   node scripts/ci-select.mjs                          # this branch against origin/develop
//   node scripts/ci-select.mjs --paths-from <file>      # a list of paths against HEAD's graph
//   node scripts/ci-select.mjs graph [--json | --verify-msbuild]

import { execFile, spawnSync } from 'node:child_process';
import { appendFileSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { promisify } from 'node:util';
import { selectDotnet, writeFilters } from './ci-select-dotnet.mjs';
import { selectE2e, selectFrontend } from './ci-select-frontend.mjs';
import { everything, selectIntegration } from './ci-select-integration.mjs';
import { FullRun, findGraphViolations, git, openRevision, projectGraph, resolveReference, splitNul } from './ci-select-revision.mjs';
import { SOLUTION, owningProject } from './repository-scope.mjs';

const WORKFLOW = '.github/workflows/ci.yml';
const ZERO_SHA = /^0*$/;
const LARGEST_SELECTION_BYTES = 900 * 1024;
const PARALLEL_MSBUILDS = 4;

const GLOBAL_NAMES = new Set([
  'Directory.Build.props',
  'Directory.Build.targets',
  'Directory.Packages.props',
  'NuGet.config',
  'global.json',
  '.editorconfig',
  '.gitattributes',
  'BannedSymbols.txt',
  'SonarLint.xml',
]);
const GLOBAL_FILES = new Set([
  SOLUTION,
  '.config/dotnet-tools.json',
  'package.json',
  'pnpm-lock.yaml',
  'pnpm-workspace.yaml',
  'tsconfig.base.json',
  'eslint.config.mjs',
  'eslint.frontend-imports.mjs',
  'eslint.settle-rule.mjs',
]);
const GLOBAL_ROOTS = ['build/guards/', '.github/workflows/', '.github/actions/'];

// Read by Architecture.Tests and the node guards only, and those run every time.
const GUARD_ONLY_ROOTS = ['docs/', 'specs/', '.claude/', '.specify/', '.devcontainer/', '.vscode/', '.husky/', 'deploy/', 'scripts/'];
const GUARD_ONLY_FILES = new Set(['CLAUDE.md', 'README.md', 'CONTRIBUTING.md']);

const startsWithAny = (file, roots) => roots.some((root) => file.startsWith(root));

// Derived, so a script the workflow runs cannot be missing: every scripts/ name in ci.yml, then every script
// those files name. A mention in a comment counts too, which only ever runs more.
export function workflowScripts(revision) {
  const found = new Set();
  const queue = [WORKFLOW];
  while (queue.length > 0) {
    for (const [file, text] of revision.read(queue.splice(0))) {
      const names = file === WORKFLOW ? [...text.matchAll(/scripts\/[\w./-]+/g)].map(([name]) => name.replace(/[.]+$/, '')) : [...text.matchAll(/[\w-]+(?:\.[\w-]+)*\.(?:mjs|sh|ps1|json)\b/g)].map(([name]) => `scripts/${name}`);
      for (const name of names) {
        if (name.endsWith('.test.mjs') || !revision.files.has(name) || found.has(name)) continue;
        found.add(name);
        queue.push(name);
      }
    }
  }
  return found;
}

// In any folder: it changes how files must look that the diff does not name.
const PRETTIER_CONFIG = /^(\.prettier(rc|ignore)|prettier\.config\.)/;

const isGlobal = (file, scripts) =>
  PRETTIER_CONFIG.test(path.posix.basename(file)) || GLOBAL_NAMES.has(path.posix.basename(file)) || GLOBAL_FILES.has(file) || startsWithAny(file, GLOBAL_ROOTS) || scripts.has(file);

function projectOwners(file, revisions) {
  if (!/^(src|tests)\//.test(file)) return [];
  const owners = revisions.map((revision) => owningProject(file, revision.list)).filter((project) => project !== null);
  return [...new Set(owners)];
}

export function ownerOf(file, { revisions, scripts }) {
  if (isGlobal(file, scripts)) return { kind: 'global' };
  if (startsWithAny(file, GUARD_ONLY_ROOTS) || GUARD_ONLY_FILES.has(file)) return { kind: 'guards' };
  const projects = projectOwners(file, revisions);
  if (projects.length > 0) return { kind: 'dotnet', projects };
  const directory = /^apps\/[^/]+(?=\/)/.exec(file)?.[0];
  if (directory && revisions.some((revision) => revision.files.has(`${directory}/package.json`))) return { kind: 'frontend', directory };
  if (file.startsWith('e2e/') || file === 'playwright.config.ts') return { kind: 'e2e' };
  return { kind: 'unknown' };
}

const oneLine = (text) => String(text).replace(/[\p{Cc}`<]/gu, '?');

function resolveCommit(cwd, name, reference) {
  if (!reference || ZERO_SHA.test(reference)) throw new FullRun(`no usable ${name} commit`);
  const result = spawnSync('git', ['rev-parse', '--verify', '--quiet', '--end-of-options', `${reference}^{commit}`], { cwd, encoding: 'utf8' });
  if (result.status !== 0) throw new FullRun(`the ${name} commit ${reference} is not reachable`);
  return result.stdout.trim();
}

function changedPaths(cwd, base, head) {
  // --no-renames lists a moved file under its old name and its new one.
  const files = splitNul(git(cwd, ['diff', '--no-renames', '--name-only', '-z', base, head]));
  if (files.length === 0) throw new FullRun('the diff is empty');
  return files;
}

// The diff comes from the head of the pull request, the tree from what CI checks out: its merge with develop.
function readDiff({ cwd, base, head, merged, pathsFrom }) {
  if (pathsFrom) {
    const revision = openRevision(cwd, resolveCommit(cwd, 'head', head));
    return { files: readFileSync(pathsFrom, 'utf8').split('\n').filter(Boolean), revisions: [revision, revision] };
  }
  const headCommit = resolveCommit(cwd, 'head', head);
  // The merge base, so a stacked pull request also covers the parent it is built on.
  const mergeBase = git(cwd, ['merge-base', resolveCommit(cwd, 'base', base), headCommit]).toString('utf8').trim();
  return { base: mergeBase, files: changedPaths(cwd, mergeBase, headCommit), revisions: [openRevision(cwd, mergeBase), openRevision(cwd, merged ? resolveCommit(cwd, 'merge', merged) : headCommit)] };
}

export function describeDiff(options) {
  const { event, baseRef, headRef } = options;
  if (options.mode === 'full') throw new FullRun('a full run was asked for');
  if (event && event !== 'pull_request') throw new FullRun(`a ${event} run covers everything`);
  if (baseRef === 'main') throw new FullRun('a pull request into main covers everything');
  // The verdict belongs to the commit, and this one is merged to main as well.
  if (/^(hotfix|release)\//.test(headRef ?? '')) throw new FullRun('the commits of a hotfix or release branch also go to main');

  const { base, files, revisions } = readDiff(options);
  const [, head] = revisions;
  const violation = findGraphViolations(head)[0];
  if (violation) throw new FullRun(`the project graph cannot be read: ${violation}`);

  const scripts = new Set(revisions.flatMap((revision) => [...workflowScripts(revision)]));
  const paths = files.map((file) => ({ path: file, owner: ownerOf(file, { revisions, scripts }) }));
  const forcing = paths.find(({ owner }) => owner.kind === 'global') ?? paths.find(({ owner }) => owner.kind === 'unknown');
  if (forcing) {
    const why = forcing.owner.kind === 'global' ? 'is read by every job' : 'has no known owner';
    throw Object.assign(new FullRun(`${forcing.path} ${why}`), { paths });
  }
  return { base, paths, revisions };
}

const listed = (names) => (names.length > 0 ? names.join(', ') : 'none');
const testFolder = (project) => path.posix.basename(path.posix.dirname(project));
const e2eLintOf = ({ e2eLint }) => (e2eLint ? ['the e2e lint'] : []);

const plural = (count, noun) => `${count} ${noun}${count === 1 ? '' : 's'}`;

const fullSelection = (reason, paths = []) => ({ mode: 'full', reason: oneLine(reason), paths, integration: everything(), frontend: { scope: 'all' }, e2e: { run: true } });

export function select(options) {
  try {
    const diff = describeDiff(options);
    return {
      mode: 'selective',
      base: diff.base,
      reason: plural(diff.paths.length, 'changed path'),
      paths: diff.paths,
      dotnet: selectDotnet(diff),
      integration: selectIntegration(diff),
      frontend: selectFrontend(diff),
      e2e: selectE2e(diff),
    };
  } catch (error) {
    return fullSelection(error instanceof FullRun ? error.message : `the selection failed: ${error.message}`, error.paths);
  }
}

function toOutputs(selection) {
  const { mode, reason, base, integration, frontend, e2e } = selection;
  const outputs = {
    mode,
    reason,
    selection: JSON.stringify(selection),
    base: base ?? '',
    frontend: frontend.scope,
    integration: integration.scope,
    integration_matrix: JSON.stringify(integration.matrix),
    integration_partition_guard: integration.partitionGuard,
    e2e: e2e.run,
  };
  return Buffer.byteLength(outputs.selection) > LARGEST_SELECTION_BYTES ? toOutputs(fullSelection('the selection is too large to hand over')) : outputs;
}

const OWNER_TEXT = {
  global: () => 'read by every job',
  guards: () => 'guards only',
  dotnet: ({ projects }) => projects.map((project) => path.posix.basename(project, '.csproj')).join(', '),
  frontend: ({ directory }) => directory,
  e2e: () => 'e2e suite',
  unknown: () => 'no known owner',
};

function describeSelection({ mode, dotnet, integration, frontend, e2e }) {
  if (mode === 'full') return ['- everything'];
  return [
    `- .NET tests: ${listed(dotnet.testProjects.map(testFolder))}`,
    `- coverage gates: ${listed(dotnet.coverageScope)}`,
    `- integration: ${integration.scope === 'all' ? 'the whole suite' : listed(integration.contexts)}`,
    `- frontend: ${listed([...frontend.packages, ...e2eLintOf(frontend)])}`,
    `- e2e: ${e2e.run ? `yes, because of \`${oneLine(e2e.trigger)}\`` : 'no, a browser cannot reach any changed path'}`,
  ];
}

function renderSummary(selection) {
  const lines = [`## CI selection: ${selection.mode}`, '', selection.reason.replaceAll('[', '\\['), '', ...describeSelection(selection), '', 'Changed paths and their owners:', ''];
  for (const { path: file, owner } of selection.paths) lines.push(`- \`${oneLine(file)}\`: ${oneLine(OWNER_TEXT[owner.kind](owner))}`);
  return `${lines.join('\n')}\n`;
}

// What `backend` and `frontend` read: paths of files outside the checkout, so that no later step sees them.
function handOver(selection, { cwd, filters, githubEnv }) {
  const everythingAt = { BUILD_TARGET: SOLUTION, FORMAT_TARGET: SOLUTION, FIXTURE_LOGIC: true, COVERAGE_SELECTION: 'none', FRONTEND_SCOPE: 'all', FRONTEND_FILTERS: 'none', E2E_LINT: false, PRETTIER_FILES: 'none' };
  if (selection.mode === 'full') return writeOutputs(githubEnv, everythingAt);
  mkdirSync(filters, { recursive: true });
  const { build, format } = writeFilters({ dotnet: selection.dotnet, root: cwd, directory: filters });
  const file = path.join(filters, 'selection.json');
  writeFileSync(file, JSON.stringify(selection));
  return writeOutputs(githubEnv, { BUILD_TARGET: build, FORMAT_TARGET: format ?? 'none', FIXTURE_LOGIC: selection.dotnet.fixtureLogic, COVERAGE_SELECTION: file, ...frontendPart(selection.frontend, filters) });
}

function frontendPart({ scope, packages, e2eLint, prettierFiles }, directory) {
  const list = path.join(directory, 'prettier-files');
  // Separated by NUL, the one character a file name cannot hold.
  if (prettierFiles.length > 0) writeFileSync(list, prettierFiles.map((file) => `${file}\0`).join(''));
  return {
    FRONTEND_SCOPE: scope,
    FRONTEND_FILTERS: packages.map((name) => `--filter ${name}`).join(' ') || 'none',
    E2E_LINT: e2eLint,
    PRETTIER_FILES: prettierFiles.length > 0 ? list : 'none',
  };
}

const writeOutputs = (file, outputs) =>
  appendFileSync(
    file,
    Object.entries(outputs)
      .map(([key, value]) => `${key}=${value}\n`)
      .join(''),
  );

function parseOptions(args) {
  // The full name: a tag called origin/develop would win over the short one.
  const options = { cwd: process.cwd(), base: 'refs/remotes/origin/develop', head: 'HEAD', mode: 'auto' };
  const names = { '--event': 'event', '--base-ref': 'baseRef', '--head-ref': 'headRef', '--base': 'base', '--head': 'head', '--merged': 'merged', '--mode': 'mode', '--github-output': 'githubOutput', '--summary': 'summary', '--json': 'json', '--paths-from': 'pathsFrom', '--filters': 'filters', '--github-env': 'githubEnv' };
  for (let index = 0; index < args.length; index += 2) {
    const name = names[args[index]];
    if (name === undefined || args[index + 1] === undefined) throw new Error(`unknown or incomplete option ${args[index]}`);
    options[name] = args[index + 1];
  }
  return options;
}

const run = promisify(execFile);

async function msbuildReferences(cwd, project) {
  const { stdout } = await run('dotnet', ['msbuild', project, '-getItem:ProjectReference'], { cwd, maxBuffer: 64 * 1024 * 1024 });
  const items = JSON.parse(stdout).Items?.ProjectReference ?? [];
  return items.map(({ Identity }) => resolveReference(project, Identity)).sort();
}

export async function compareWithMsbuild(cwd, graph) {
  const differences = [];
  const queue = [...graph];
  const worker = async () => {
    for (let next = queue.shift(); next !== undefined; next = queue.shift()) {
      const [project, references] = next;
      const evaluated = await msbuildReferences(cwd, project);
      if (JSON.stringify(evaluated) !== JSON.stringify(references)) {
        differences.push(`${project}\n  read:    ${references.join(', ') || 'none'}\n  MSBuild: ${evaluated.join(', ') || 'none'}`);
      }
    }
  };
  await Promise.all(Array.from({ length: PARALLEL_MSBUILDS }, worker));
  return differences;
}

async function graphCommand([option]) {
  const cwd = process.cwd();
  const graph = projectGraph(openRevision(cwd, 'HEAD'));
  if (option !== '--verify-msbuild') {
    console.log(JSON.stringify(Object.fromEntries(graph), null, 2));
    return 0;
  }
  const differences = await compareWithMsbuild(cwd, graph);
  for (const difference of differences) console.error(difference);
  console.log(`${graph.size} projects compared with MSBuild, ${differences.length} differ.`);
  return differences.length === 0 ? 0 : 1;
}

function selectCommand(args) {
  const options = parseOptions(args);
  // First, so that anything going wrong below leaves a full run behind.
  if (options.githubOutput) writeOutputs(options.githubOutput, toOutputs(fullSelection('the selection was not computed')));

  const selection = select(options);
  const summary = renderSummary(selection);
  if (options.githubOutput) writeOutputs(options.githubOutput, toOutputs(selection));
  if (options.filters) handOver(selection, options);
  if (options.summary) appendFileSync(options.summary, summary);
  if (options.json === '-') console.log(JSON.stringify(selection, null, 2));
  else if (options.json) writeFileSync(options.json, JSON.stringify(selection));
  // In a job the summary would put file names into the log, where a name can read as a workflow command.
  if (!options.summary && !options.filters && options.json !== '-') process.stdout.write(summary);
  return 0;
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  const [command, ...rest] = process.argv.slice(2);
  process.exitCode = command === 'graph' ? await graphCommand(rest) : selectCommand(process.argv.slice(2));
}
