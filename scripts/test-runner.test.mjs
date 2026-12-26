// Runs outside `dotnet test`, because a switch back to the old runner could keep a .NET guard from running at all.

import assert from 'node:assert/strict';
import { readdirSync, readFileSync } from 'node:fs';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';

const repositoryRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const read = (...segments) => readFileSync(path.join(repositoryRoot, ...segments), 'utf8');

const testProjects = readdirSync(path.join(repositoryRoot, 'tests'), { recursive: true })
  .filter((file) => file.endsWith('.csproj'))
  .map((file) => [file, read('tests', file)]);

test('global.json selects Microsoft.Testing.Platform for dotnet test', () => {
  assert.equal(JSON.parse(read('global.json').replace(/^\uFEFF/, '')).test?.runner, 'Microsoft.Testing.Platform');
});

test('every test project brings the runner and the hang dump the test steps ask for', () => {
  assert.notEqual(testProjects.length, 0);
  for (const [file, text] of testProjects) {
    for (const name of ['xunit.v3', 'Microsoft.Testing.Extensions.HangDump']) {
      assert.ok(text.includes(`<PackageReference Include="${name}" />`), `${file} does not reference ${name}`);
    }
  }
});
