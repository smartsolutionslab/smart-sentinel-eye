import { test, expect, type Page } from '@playwright/test';
import { signInAsOperator } from './support/sign-in';

const storesASession = (page: Page) =>
  page.evaluate(() => Object.keys(window.sessionStorage).some((key) => key.startsWith('oidc.user:')));

test('signing out ends the session at the identity provider', async ({ page }) => {
  await signInAsOperator(page);

  await page.getByRole('button', { name: 'Sign out' }).click();

  const signIn = page.getByRole('button', { name: 'Sign in' });
  await expect(signIn).toBeVisible();
  expect(await storesASession(page)).toBe(false);

  // The provider's own session has ended too: it asks for the password instead of signing straight back in.
  await signIn.click();
  await expect(page.locator('#password')).toBeVisible();
});
