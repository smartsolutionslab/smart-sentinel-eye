import { expect, test } from '@playwright/test';

test('a seeded failure inside the selection', () => {
  expect('seeded failure').toBe('inside the selection');
});
