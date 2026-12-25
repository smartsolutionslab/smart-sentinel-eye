import { test, expect, type Browser, type Page } from '@playwright/test';
import { signInToKiosk } from './support/kiosk-session';
import { ONE_ORIGIN } from './support/origins';

/**
 * Spec 051 US3 — screens coming back from one outage do not arrive together.
 *
 * <p>
 * <b>The only story here that does not exist at a single screen.</b> One kiosk
 * retrying is harmless. Twenty in lockstep against a service that has just come
 * back are a self-inflicted second outage, and twenty is the constitution's
 * number.
 * </p>
 *
 * <p>
 * <b>Twenty are not exercised.</b> Four are, and what is demonstrated is the
 * spread rather than the scale. The verification note says so rather than
 * letting a green run here imply a wall was watched.
 * </p>
 */

const SCREENS = 4;

/** Enough for a wait of eight seconds, where the jitter is wide against a loaded machine's own delays. */
const ATTEMPTS = 5;

/** A signed-in screen whose renewals are cut off, recording when each is attempted. */
async function screenUnderOutage(
  browser: Browser,
): Promise<{ page: Page; attempts: number[]; close: () => Promise<void> }> {
  const context = await browser.newContext({ baseURL: ONE_ORIGIN, ignoreHTTPSErrors: true });
  const page = await context.newPage();
  await signInToKiosk(page);

  const attempts: number[] = [];
  await page.route('**/protocol/openid-connect/token', async (route) => {
    attempts.push(Date.now());
    await route.abort('failed');
  });

  await page.evaluate(() => {
    const key = Object.keys(window.localStorage).find((candidate) => candidate.startsWith('oidc.user:'));
    const user = JSON.parse(window.localStorage.getItem(key ?? '') ?? '{}') as Record<string, unknown>;
    user['expires_at'] = Math.floor(Date.now() / 1000) - 3_600;
    window.localStorage.setItem(key ?? '', JSON.stringify(user));
  });
  await page.reload();

  return { page, attempts, close: () => context.close() };
}

test('several screens recovering from one outage do not arrive together', async ({ browser }) => {
  test.setTimeout(600_000);

  const screens: Awaited<ReturnType<typeof screenUnderOutage>>[] = [];
  for (let index = 0; index < SCREENS; index += 1) {
    screens.push(await screenUnderOutage(browser));
  }

  for (const screen of screens) {
    await expect(screen.page.getByTestId('identity-reconnecting')).toBeVisible({ timeout: 60_000 });
  }

  await expect
    .poll(() => Math.min(...screens.map((screen) => screen.attempts.length)), { timeout: 60_000 })
    .toBeGreaterThanOrEqual(ATTEMPTS);

  // The waits between one screen's attempts, not the moments: the screens started one after another, so their
  // moments differ even when every one of them waits exactly as long as the next.
  const waits = screens.map(({ attempts }) =>
    attempts.slice(1, ATTEMPTS).map((attempt, index) => attempt - (attempts[index] ?? 0)),
  );
  const spreads = (waits[0] ?? []).map((_, step) => {
    const sameStep = waits.map((screen) => screen[step] ?? 0);
    return Math.max(...sameStep) - Math.min(...sameStep);
  });

  expect(Math.max(...spreads), `screens must not all wait equally long: ${JSON.stringify(waits)}`).toBeGreaterThan(500);

  await Promise.all(screens.map((screen) => screen.close()));
});
