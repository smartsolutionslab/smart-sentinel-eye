// Which .NET test projects a diff reaches, and which coverage gates it can move.

import { writeFileSync } from 'node:fs';
import path from 'node:path';
import { SOLUTION } from './repository-scope.mjs';
import { projectGraph, projectsIn } from './ci-select-revision.mjs';

const ARCHITECTURE_TESTS = 'tests/Architecture.Tests/';
const INTEGRATION_TESTS = 'tests/Integration.Tests/';
const THRESHOLDS = 'scripts/coverage-thresholds.json';

// A project reference says nothing about these: they read the repository as files.
const READS_THE_REPOSITORY = /SmartSentinelEye\.slnx|CallerFilePath|GetParent\(|"(?:src|apps|docs|deploy|\.github)"/;
const WALKS_UP = /\bDirectoryInfo\b[\s\S]*\.Parent\b/;

const isTestProject = (project) => project.startsWith('tests/');
const isUnitTestProject = (project) => isTestProject(project) && !project.startsWith(INTEGRATION_TESTS);
const assemblyOf = (project) => path.posix.basename(project, '.csproj');

function closure(starts, edges) {
  const reached = new Set(starts);
  for (const project of reached) for (const next of edges.get(project) ?? []) reached.add(next);
  return reached;
}

function referrersIn(graphs) {
  const referrers = new Map();
  for (const graph of graphs) {
    for (const [project, references] of graph) {
      for (const reference of references) referrers.set(reference, new Set([...(referrers.get(reference) ?? []), project]));
    }
  }
  return referrers;
}

export function repositoryReaders(revision) {
  const sources = [...revision.files].filter((file) => file.startsWith('tests/') && file.endsWith('.cs') && !file.startsWith(INTEGRATION_TESTS));
  const folders = new Set();
  for (const [file, text] of revision.read(sources)) {
    if (READS_THE_REPOSITORY.test(text) || WALKS_UP.test(text)) folders.add(file.split('/').slice(0, 2).join('/'));
  }
  return projectsIn(revision)
    .filter((project) => folders.has(path.posix.dirname(project)))
    .sort();
}

export function gatedAssemblies(revision) {
  const projects = new Map(projectsIn(revision).map((project) => [assemblyOf(project), project]));
  const thresholds = JSON.parse(revision.read([THRESHOLDS]).get(THRESHOLDS));
  return Object.keys(thresholds).map((assembly) => ({ assembly, project: projects.get(assembly), testProject: projects.get(`${assembly}.Tests`) }));
}

export function selectDotnet({ paths, revisions }) {
  const [, head] = revisions;
  const graphs = revisions.map(projectGraph);
  const referrers = referrersIn(graphs);
  const [, headGraph] = graphs;

  const changed = new Set(paths.flatMap(({ owner }) => owner.projects ?? []));
  const production = [...changed].filter((project) => !isTestProject(project));
  const reachedByProduction = closure(production, referrers);

  const inScope = gatedAssemblies(head).filter(({ project, testProject }) => reachedByProduction.has(project) || changed.has(testProject));
  const covering = inScope.filter(({ project }) => project).flatMap(({ project }) => [...closure([project], referrers)]);

  const testProjects = new Set(
    [...reachedByProduction, ...changed, ...covering, ...repositoryReaders(head), ...projectsIn(head).filter((project) => project.startsWith(ARCHITECTURE_TESTS))].filter(
      (project) => isUnitTestProject(project) && headGraph.has(project),
    ),
  );
  const integrationTests = projectsIn(head).filter((project) => project.startsWith(INTEGRATION_TESTS));
  const fixtureLogic = integrationTests.some((project) => reachedByProduction.has(project) || changed.has(project));

  // A changed project must still compile when nothing selected references it.
  const tested = [...testProjects, ...(fixtureLogic ? integrationTests : [])];
  const compiled = closure(tested, headGraph);
  const unreferenced = [...changed].filter((project) => headGraph.has(project) && !compiled.has(project));

  const formatProjects = new Set(
    paths.filter(({ path: file, owner }) => /\.cs(proj)?$/.test(file) && head.files.has(file) && owner.projects).flatMap(({ owner }) => owner.projects.filter((project) => headGraph.has(project))),
  );

  const dotnet = {
    testProjects: [...testProjects].sort(),
    coverageScope: inScope.map(({ assembly }) => assembly).sort(),
    fixtureLogic,
    buildProjects: [...tested, ...unreferenced].sort(),
    formatProjects: [...formatProjects].sort(),
  };

  const solution = head.read([SOLUTION]).get(SOLUTION) ?? '';
  const outside = [...dotnet.buildProjects, ...dotnet.formatProjects].find((project) => !solution.includes(`"${project}"`));
  if (outside) throw new Error(`${outside} is not in ${SOLUTION}`);
  return dotnet;
}

// Solution filters live outside the checkout, so they name the solution by its full path.
export function writeFilters({ dotnet, root, directory }) {
  const filter = (name, projects) => {
    if (projects.length === 0) return undefined;
    const file = path.join(directory, `${name}.slnf`);
    writeFileSync(file, JSON.stringify({ solution: { path: path.resolve(root, SOLUTION), projects } }, null, 2));
    return file;
  };
  return { build: filter('build', dotnet.buildProjects), format: filter('format', dotnet.formatProjects) };
}
