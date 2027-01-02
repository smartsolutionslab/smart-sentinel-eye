// A cloud session's branch (claude/...) carries no spec number, so .specify/feature.json names the feature.
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { cpSync, mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { test } from 'node:test';
import { fileURLToPath } from 'node:url';

const scripts = fileURLToPath(new URL('../.specify/scripts', import.meta.url));
const withoutPwsh = spawnSync('pwsh', ['-Version']).status === 0 ? false : 'pwsh is not installed';
const feature = 'specs/001-a-feature';

function repositoryOnCloudBranch(t) {
  const root = mkdtempSync(join(tmpdir(), 'speckit-'));
  t.after(() => rmSync(root, { recursive: true, force: true }));
  cpSync(scripts, join(root, '.specify/scripts'), { recursive: true });
  mkdirSync(join(root, feature), { recursive: true });
  for (const file of ['spec.md', 'plan.md', 'tasks.md']) {
    writeFileSync(join(root, feature, file), '# A feature\n');
  }
  const git = (...args) => assert.equal(spawnSync('git', args, { cwd: root }).status, 0, `git ${args[0]}`);
  git('init', '--quiet', '--initial-branch', 'claude/some-name');
  git('-c', 'user.name=t', '-c', 'user.email=t@example.invalid', 'commit', '--quiet', '--allow-empty', '-m', 'start');
  return root;
}

function checkPrerequisites(root, ...args) {
  const { SPECIFY_FEATURE, SPECIFY_FEATURE_DIRECTORY, ...env } = process.env;
  const script = join(root, '.specify/scripts/powershell/check-prerequisites.ps1');
  return spawnSync('pwsh', ['-NoProfile', '-File', script, '-Json', ...args], { cwd: root, env, encoding: 'utf8' });
}

test('feature.json names the feature on a branch without a spec number', { skip: withoutPwsh }, (t) => {
  const root = repositoryOnCloudBranch(t);
  writeFileSync(join(root, '.specify/feature.json'), JSON.stringify({ feature_directory: feature }));

  for (const args of [['-PathsOnly'], ['-RequireTasks', '-IncludeTasks']]) {
    const result = checkPrerequisites(root, ...args);

    assert.equal(result.status, 0, result.stderr);
    assert.match(JSON.parse(result.stdout).FEATURE_DIR.replaceAll('\\', '/'), /specs\/001-a-feature$/);
  }
});

test('without feature.json such a branch is still refused', { skip: withoutPwsh }, (t) => {
  const result = checkPrerequisites(repositoryOnCloudBranch(t), '-PathsOnly');

  assert.equal(result.status, 1);
  assert.match(result.stderr, /Not on a feature branch/);
});
