// One commit of the repository as the selection rules see it, read from git without a checkout.

import { spawnSync } from 'node:child_process';
import path from 'node:path';
import { SOLUTION } from './repository-scope.mjs';

const VALID_NAME = /^@?[A-Za-z][A-Za-z0-9.@/_-]*$/;

// The reason why this run has to test everything.
export class FullRun extends Error {}

export function requireValidNames(names) {
  const invalid = names.find((name) => !VALID_NAME.test(name));
  if (invalid !== undefined) throw new FullRun(`${invalid} is not a valid name`);
  return names;
}

export function git(cwd, args, input) {
  const result = spawnSync('git', ['-c', 'core.quotepath=false', ...args], { cwd, input, maxBuffer: 1024 * 1024 * 1024 });
  if (result.status !== 0) throw new FullRun(`git ${args[0]} failed`);
  return result.stdout;
}

export const splitNul = (buffer) => buffer.toString('utf8').split('\0').filter(Boolean);

function readBlobs(cwd, revision, files) {
  const contents = new Map();
  const asked = files.filter((file) => !file.includes('\n'));
  if (asked.length === 0) return contents;
  const output = git(cwd, ['cat-file', '--batch'], asked.map((file) => `${revision}:${file}\n`).join(''));
  let offset = 0;
  for (const file of asked) {
    const headerEnd = output.indexOf(10, offset);
    const [, type, size] = output.toString('utf8', offset, headerEnd).split(' ').slice(-3);
    if (type !== 'blob') throw new FullRun(`git could not read ${file}`);
    const start = headerEnd + 1;
    contents.set(file, output.toString('utf8', start, start + Number(size)));
    offset = start + Number(size) + 1;
  }
  return contents;
}

export function openRevision(cwd, revision) {
  const files = new Set(splitNul(git(cwd, ['ls-tree', '-r', '--name-only', '-z', revision])));
  const directories = new Map();
  for (const file of files) {
    const directory = path.posix.dirname(file);
    const key = directory === '.' ? '' : directory;
    directories.set(key, [...(directories.get(key) ?? []), path.posix.basename(file)]);
  }
  const cache = new Map();
  const read = (wanted) => {
    const existing = wanted.filter((file) => files.has(file));
    for (const [file, content] of readBlobs(cwd, revision, existing.filter((file) => !cache.has(file)))) cache.set(file, content);
    return new Map(existing.map((file) => [file, cache.get(file)]));
  };
  return { files, read, list: (directory) => directories.get(directory) ?? [] };
}

export const projectsIn = (revision) => [...revision.files].filter((file) => file.endsWith('.csproj') && /^(src|tests)\//.test(file));

const REFERENCE = /<ProjectReference\b[^>]*?\bInclude="([^"]*)"/g;
export const resolveReference = (project, include) => path.posix.normalize(path.posix.join(path.posix.dirname(project), include.replaceAll('\\', '/')));

// The text equals MSBuild's own answer only while findGraphViolations finds nothing.
export function projectGraph(revision) {
  const contents = revision.read(projectsIn(revision));
  return new Map([...contents].map(([project, text]) => [project, [...text.matchAll(REFERENCE)].map((match) => resolveReference(project, match[1])).sort()]));
}

export function findGraphViolations(revision) {
  const projects = projectsIn(revision);
  const violations = [];
  for (const [project, text] of revision.read(projects)) {
    if (/<Import\b/.test(text)) violations.push(`${project} imports another file`);
    if (/<(?:Compile|Content|None|EmbeddedResource)\b[^>]*\bInclude="[^"]*(?:\.\.|\$\()/.test(text)) violations.push(`${project} takes a file from outside its folder`);
    if (/<ProjectReference\b[^>]*\bCondition=/.test(text) || /<(ItemGroup|When)\b[^>]*\bCondition=(?:(?!<\/\1>)[\s\S])*<ProjectReference\b/.test(text)) {
      violations.push(`${project} has a conditional ProjectReference`);
    }
    if ((text.match(/<ProjectReference\b/g) ?? []).length !== [...text.matchAll(REFERENCE)].length) violations.push(`${project} has a ProjectReference without Include`);
    for (const [, include] of text.matchAll(REFERENCE)) {
      if (/\$\(|\*|%\(/.test(include)) violations.push(`${project} computes the reference ${include}`);
      else if (!revision.files.has(resolveReference(project, include))) violations.push(`${project} references ${include}, which does not exist`);
    }
  }
  const shared = [...revision.files].filter((file) => /(^|\/)Directory\.Build\.(props|targets)$/.test(file));
  for (const [file, text] of revision.read(shared)) {
    if (text.includes('ProjectReference')) violations.push(`${file} adds ProjectReferences`);
  }
  const solution = revision.read([SOLUTION]).get(SOLUTION) ?? '';
  for (const project of projects) if (!solution.includes(`"${project}"`)) violations.push(`${project} is not in ${SOLUTION}`);
  for (const [, project] of solution.matchAll(/<Project\b[^>]*\bPath="([^"]+)"/g)) {
    if (!revision.files.has(project.replaceAll('\\', '/'))) violations.push(`${project} is in ${SOLUTION} but does not exist`);
  }
  return violations;
}
