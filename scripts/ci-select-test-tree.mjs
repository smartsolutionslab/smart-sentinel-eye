// A small repository for the selector's tests: three contexts, two apps, one unit test project per layer.

import { spawnSync } from 'node:child_process';
import { mkdirSync, mkdtempSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';

export const contexts = ['CameraCatalog', 'Automation', 'Identity'];

const project = (...references) =>
  `<Project Sdk="Microsoft.NET.Sdk">\n  <ItemGroup>\n${references.map((reference) => `    <ProjectReference Include="${reference}" />\n`).join('')}  </ItemGroup>\n</Project>\n`;

export const projectPath = (name) => {
  const [root, folder] = name.endsWith('.Tests') ? ['tests', name] : ['src', name.replace(/^(\w+)\.(Domain|Application|Infrastructure|Api)$/, '$1/$2')];
  return `${root}/${folder}/SmartSentinelEye.${name}.csproj`;
};

const reference = (from, to) => path.posix.relative(path.posix.dirname(projectPath(from)), projectPath(to)).replaceAll('/', '\\');

export function miniatureTree() {
  const references = { 'Shared.Kernel': [], AppHost: [], 'Architecture.Tests': [], 'Integration.Tests': ['AppHost'], 'Shared.Kernel.Tests': ['Shared.Kernel'] };
  for (const context of contexts) {
    references[`${context}.Domain`] = ['Shared.Kernel'];
    references[`${context}.Application`] = [`${context}.Domain`];
    references[`${context}.Infrastructure`] = [`${context}.Application`];
    references[`${context}.Api`] = [`${context}.Infrastructure`];
    references[`${context}.Domain.Tests`] = [`${context}.Domain`];
    references[`${context}.Application.Tests`] = [`${context}.Application`];
    references.AppHost.push(`${context}.Api`);
    references['Architecture.Tests'].push(`${context}.Api`);
  }
  const projects = Object.keys(references);
  const gated = projects.filter((name) => /^(Shared\.Kernel|\w+\.(Domain|Application))$/.test(name));
  const files = {
    'SmartSentinelEye.slnx': `<Solution>\n${projects.map((name) => `  <Project Path="${projectPath(name)}" />\n`).join('')}</Solution>\n`,
    'package.json': '{}\n',
    'CLAUDE.md': '# seed\n',
    'docs/adr/0001-seed.md': '# seed\n',
    'specs/001-seed/spec.md': '# seed\n',
    '.github/workflows/ci.yml': 'jobs:\n  a:\n    steps:\n      - run: node scripts/run.mjs\n',
    'scripts/run.mjs': "import './imported.mjs';\n",
    'scripts/imported.mjs': '\n',
    'scripts/not-run.mjs': '\n',
    'scripts/coverage-thresholds.json': `${JSON.stringify(Object.fromEntries(gated.map((name) => [`SmartSentinelEye.${name}`, 80])))}\n`,
    'apps/shared/package.json': '{ "name": "@x/shared" }\n',
    'apps/shared/src/a.ts': 'export {};\n',
    'apps/kiosk-web/package.json': '{ "name": "@x/kiosk-web", "dependencies": { "@x/shared": "workspace:*" } }\n',
    'apps/kiosk-web/src/a.ts': 'export {};\n',
    'e2e/a.spec.ts': '\n',
    'playwright.config.ts': '\n',
    'tests/Integration.Tests/Fixtures/Fixture.cs': 'namespace SmartSentinelEye.Integration.Tests.Fixtures;\n',
  };
  for (const name of projects) {
    files[projectPath(name)] = project(...references[name].map((to) => reference(name, to)));
    files[`${path.posix.dirname(projectPath(name))}/Code.cs`] = `// ${name}\n`;
  }
  for (const context of contexts) files[`tests/Integration.Tests/${context}/SomeTests.cs`] = `namespace SmartSentinelEye.Integration.Tests.${context};\n`;
  return files;
}

export function git(directory, ...args) {
  const result = spawnSync('git', args, { cwd: directory, encoding: 'utf8' });
  if (result.status !== 0) throw new Error(`git ${args.join(' ')}: ${result.stderr}`);
  return result.stdout.trim();
}

export function write(directory, file, content) {
  const target = path.join(directory, file);
  mkdirSync(path.dirname(target), { recursive: true });
  writeFileSync(target, content);
}

export function commit(directory, message = 'change') {
  git(directory, 'add', '-A');
  git(directory, 'commit', '-q', '--allow-empty', '-m', message);
  return git(directory, 'rev-parse', 'HEAD');
}

export function createRepository(files = miniatureTree()) {
  const directory = mkdtempSync(path.join(tmpdir(), 'ci-select-'));
  git(directory, 'init', '-q', '-b', 'develop');
  for (const [key, value] of [['user.email', 'test@example.invalid'], ['user.name', 'test'], ['commit.gpgsign', 'false']]) git(directory, 'config', key, value);
  for (const [file, content] of Object.entries(files)) write(directory, file, content);
  return { directory, base: commit(directory, 'base') };
}

// One repository per change; `change` gets the directory, or is a list of files to touch.
export function changed(change, files) {
  const { directory, base } = createRepository(files);
  if (Array.isArray(change)) for (const file of change) write(directory, file, `changed ${file}\n`);
  else change?.(directory);
  return { cwd: directory, base, head: commit(directory), event: 'pull_request', baseRef: 'develop', mode: 'auto' };
}
