import { test, expect } from '@playwright/test';
import { signInAsOperator } from './support/sign-in';
import { expectListLoads, openSection } from './support/management-navigation';
import { defineVariable } from './support/management-variables';

// ADR-0108 — audit "read" vertical slice. An operator signs in, opens the Audit
// surface, and the trail loads from the audit-observability service *through the
// API gateway* (ADR-0106). A 401 / 404 / CORS / scope failure surfaces the
// "Could not load the audit trail" alert, so asserting the heading renders with
// no alert proves the authenticated path end to end.
test('operator opens audit and the trail loads through the gateway', async ({ page }) => {
  await signInAsOperator(page);

  await expectListLoads(page, '/audit-observability/audit', () => openSection(page, 'Audit'));
  await expect(page.getByRole('alert')).toHaveCount(0);
});

test('operator finds what they did by their own username', async ({ page }) => {
  await signInAsOperator(page);
  await openSection(page, 'System variables');
  const variable = `E2E_Audit_${Date.now()}`;
  await defineVariable(page, variable);
  await expect(page.getByText(variable)).toBeVisible();

  await openSection(page, 'Audit');
  await page.getByLabel('Actor').fill('operator');
  await page.getByLabel('Event kind').fill('SystemVariableDefinedV1');

  // The row reaches the trail by message, so the first search can be too early.
  await expect(async () => {
    await page.getByRole('button', { name: 'Search' }).click();
    await expect(page.getByRole('cell', { name: 'operator', exact: true }).first()).toBeVisible({ timeout: 2_000 });
  }).toPass({ timeout: 30_000 });

  await page.getByLabel('Actor').fill('nobody-by-this-name');
  await page.getByRole('button', { name: 'Search' }).click();
  await expect(page.getByText('Nobody has the username “nobody-by-this-name”.')).toBeVisible();
});
