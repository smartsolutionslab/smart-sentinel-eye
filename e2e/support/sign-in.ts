import { expect, type Page } from '@playwright/test';

// Constants of this shape are what the artifact scrubber finds in a report's source excerpt.
const OPERATOR_PASSWORD = 'Cobalt-Meadow-Ripple-24';
const ADMIN_PASSWORD = 'Saffron-Glacier-Tundra-71';

/** Signs in as the seeded `operator` (ADR-0108), who decides what the walls show. The console opens on Cameras. */
export async function signInAsOperator(page: Page): Promise<void> {
  await signInAsOperatorFrom(page, '/');
  await expect(page.getByRole('heading', { name: 'Cameras', exact: true })).toBeVisible();
}

/** Signs in as `admin@munich.test`, the admin of the same fab, for a test that registers, changes or retires a camera (ADR-0217). */
export async function signInAsAdmin(page: Page): Promise<void> {
  await signInFrom(page, '/', { user: 'admin@munich.test', password: ADMIN_PASSWORD });
  await expect(page.getByRole('heading', { name: 'Cameras', exact: true })).toBeVisible();
}

/** Opens `path` signed out and signs in from there, without waiting for a particular page. */
export async function signInAsOperatorFrom(page: Page, path: string): Promise<void> {
  await signInFrom(page, path, { user: 'operator', password: OPERATOR_PASSWORD });
}

async function signInFrom(page: Page, path: string, account: { user: string; password: string }): Promise<void> {
  await page.goto(path);
  await page.getByRole('button', { name: /sign in/i }).click();

  // Keycloak's own login form.
  await page.locator('#username').fill(account.user);
  await page.locator('#password').fill(account.password);
  await page.locator('#kc-login').click();
}
