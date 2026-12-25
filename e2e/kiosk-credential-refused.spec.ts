import { test, expect, type Page } from '@playwright/test';
import { signInToKiosk } from './support/kiosk-session';
import { readLiveVideoWall } from './support/live-video-wall';

/**
 * Spec 439 (issue #2781) — a wall whose every tile was refused at once says the
 * display's own access failed, tries one renewal, and tells someone what to ask
 * for if that fails.
 *
 * <p>
 * <b>Every test counts its own interceptions</b> (the spec 051 pattern): a
 * route that never fired would let each assertion below pass for the wrong
 * reason, so the count is asserted before anything that depends on it.
 * </p>
 */

const WHEP_POST = (url: URL): boolean => /\/whep(\/|$)/.test(url.pathname);
const TOKEN_ENDPOINT = '**/protocol/openid-connect/token';

/**
 * Opens the seeded wall from the picker the sign-in lands on. Callers install
 * their token-endpoint route between `signInToKiosk` and this: the SPA's own
 * authorization-code exchange also posts to that endpoint, and an interceptor
 * installed earlier would break the sign-in itself.
 */
async function openTheLiveWall(page: Page): Promise<void> {
  const wall = readLiveVideoWall();
  await page.getByRole('listitem').filter({ hasText: wall.layoutName }).getByRole('button').click();
}

test.describe('The wall knows its own credential (spec 439)', () => {
  test('mixed: a 403 tile keeps its own message and the wall shows no credential state', async ({ page }) => {
    test.setTimeout(240_000);

    let renewalCalls = 0;
    let unauthorized = 0;
    let forbidden = 0;
    await signInToKiosk(page);
    await page.route(WHEP_POST, async (route) => {
      if (unauthorized === 0) {
        unauthorized += 1;
        await route.fulfill({ status: 401, body: 'unauthorized' });
        return;
      }
      forbidden += 1;
      await route.fulfill({ status: 403, body: 'forbidden' });
    });
    await page.route(TOKEN_ENDPOINT, async (route) => {
      if (unauthorized > 0) renewalCalls += 1;
      await route.continue();
    });

    await openTheLiveWall(page);

    await expect(page.getByTestId('layout-grid')).toBeVisible();
    await expect(page.getByText('Access refused').first()).toBeVisible({ timeout: 60_000 });
    expect(unauthorized, 'the 401 interception must actually have fired').toBe(1);
    expect(forbidden, 'the 403 interception must actually have fired').toBeGreaterThan(0);

    await page.waitForTimeout(12_000);

    await expect(page.getByTestId('wall-credential-state')).toHaveCount(0);
    expect(renewalCalls, 'a 403 never triggers a renewal').toBe(0);
  });

  test('refused: a stream read answered 401 and a renewal answered invalid_grant ends on the not-authorized screen, with no wall notice', async ({
    page,
  }) => {
    test.setTimeout(240_000);

    let tokenCalls = 0;
    let readRefusals = 0;
    await signInToKiosk(page);
    // 401, not 403: only a 401 on the read asks the gateway client for a renewal.
    // No body, as the gateway answers: a text body fails the client's JSON parse,
    // which reports a parsing error instead of the 401 and never renews.
    await page.route('**/streams/**', async (route) => {
      readRefusals += 1;
      await route.fulfill({ status: 401 });
    });
    await page.route(TOKEN_ENDPOINT, async (route) => {
      tokenCalls += 1;
      await route.fulfill({
        status: 400,
        contentType: 'application/json',
        body: JSON.stringify({ error: 'invalid_grant', error_description: 'User disabled' }),
      });
    });

    await openTheLiveWall(page);

    // The grid is not waited for: the refusal takes it down again, often before a first look finds it.
    await expect(page.getByTestId('identity-not-authorized')).toBeVisible({ timeout: 60_000 });
    expect(readRefusals, 'the 401 interception must actually have fired').toBeGreaterThan(0);
    expect(tokenCalls, 'the renewal reached the provider').toBeGreaterThan(0);
    await expect(page.getByTestId('wall-credential-state')).toHaveCount(0);
  });
});
