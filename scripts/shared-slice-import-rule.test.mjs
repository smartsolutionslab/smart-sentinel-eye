// Lints probes through the real apps/shared config, so the rule is tested as `eslint src` applies it.
import assert from 'node:assert/strict';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { ESLint } from 'eslint';

const sharedApp = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', 'apps', 'shared');

async function restrictedImports(code, relativeFilePath) {
  const [result] = await new ESLint({ cwd: sharedApp }).lintText(code, {
    filePath: path.join(sharedApp, relativeFilePath),
  });
  assert.deepEqual(
    result.messages.filter((message) => message.ruleId === null),
    [],
    'the probe must parse and must not be ignored',
  );
  return result.messages.filter((message) => message.ruleId === 'no-restricted-imports');
}

const flagged = [
  ['a relative query hook', "import { useGetStreamQuery } from '../api/streams.api';"],
  ['a query hook by package name', "import { useGetStreamQuery } from '@smart-sentinel-eye/shared/api/streams.api';"],
  ['a slice object', "import { streamsApi } from '../api/streams.api';"],
  ['a re-exported query hook', "export { useGetStreamQuery } from '../api/streams.api';"],
];

for (const [description, code] of flagged) {
  test(`a shared module outside api is flagged for ${description}`, async () => {
    const problems = await restrictedImports(code, 'src/hooks/__probe__.ts');
    assert.equal(problems.length, 1);
    assert.match(problems[0].message, /second instance/);
  });
}

const allowed = [
  ['a type from a slice module', "import type { StreamHealth } from '../api/streams.api';", 'src/hooks/__probe__.ts'],
  ['a helper from api', "import { isForbidden } from '../api/problemDetail';", 'src/hooks/__probe__.ts'],
  ['a slice used inside api', "import { streamsApi } from './streams.api';", 'src/api/__probe__.ts'],
  ['a slice used in a test', "import { streamsApi } from '../api/streams.api';", 'src/hooks/__probe__.test.ts'],
];

for (const [description, code, filePath] of allowed) {
  test(`${description} is not flagged`, async () => {
    assert.deepEqual(await restrictedImports(code, filePath), []);
  });
}

test('an import with a file extension is still flagged outside api', async () => {
  const problems = await restrictedImports("import { x } from './x.js';", 'src/hooks/__probe__.ts');
  assert.equal(problems.length, 1);
});

test('the shared sources satisfy the rule', async () => {
  const results = await new ESLint({ cwd: sharedApp }).lintFiles(['src']);
  const problems = results.flatMap((result) =>
    result.messages
      .filter((message) => message.ruleId === 'no-restricted-imports')
      .map((message) => `${path.relative(sharedApp, result.filePath)}:${message.line}`),
  );
  assert.deepEqual(problems, []);
});
