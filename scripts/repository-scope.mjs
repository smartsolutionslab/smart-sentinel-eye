// Which project owns a file, and which files the format gate covers. No third-party imports: CI's selector
// runs in a job that installs no packages.

import path from 'node:path';

export const SOLUTION = 'SmartSentinelEye.slnx';

// Must stay verbatim in package.json's `format:check`; findScopeDrift and its
// guard test fail when the two disagree.
export const FORMAT_CHECK_SCOPE = Object.freeze([
  '{apps,e2e}/**/*.{ts,tsx,js,jsx,json,css,md,yaml,yml}',
  'playwright.config.ts',
]);

const SCOPE_DIRECTORIES = new Set(['apps', 'e2e']);
const SCOPE_EXTENSIONS = new Set(['.ts', '.tsx', '.js', '.jsx', '.json', '.css', '.md', '.yaml', '.yml']);
const SCOPE_FILES = new Set(['playwright.config.ts']);

export function inFormatScope(file) {
  if (SCOPE_FILES.has(file)) return true;
  const segments = file.split('/');
  return segments.length > 1 && SCOPE_DIRECTORIES.has(segments[0]) && SCOPE_EXTENSIONS.has(path.posix.extname(file));
}

export function owningProject(file, listDirectory) {
  let directory = path.posix.dirname(file);
  if (directory === '.') directory = '';
  for (;;) {
    const projects = listDirectory(directory).filter((entry) => entry.endsWith('.csproj'));
    if (projects.length === 1) return directory === '' ? projects[0] : `${directory}/${projects[0]}`;
    if (directory === '') return null;
    const parent = path.posix.dirname(directory);
    directory = parent === '.' ? '' : parent;
  }
}
