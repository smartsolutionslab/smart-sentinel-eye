import { test, expect, type Page, type Route } from '@playwright/test';
import { signInToKiosk } from './support/kiosk-session';
import { readLiveVideoWall } from './support/live-video-wall';

/**
 * A WHEP 401 retries on the capped ladder and only a 403 is terminal, so a
 * refused tile returns to Live without a reload and the wall never says its own
 * credential failed.
 *
 * Every test asserts its own interception counts before anything that depends
 * on them: a route that never fired would let each assertion below pass for
 * the wrong reason.
 */

const WALL_NOTICE_TEXT = "This display's access was refused";
const WHEP_POST = (url: URL): boolean => /\/whep(\/|$)/.test(url.pathname);
const TOKEN_ENDPOINT = '**/protocol/openid-connect/token';
const RECOVERY_TIMEOUT_MS = 60_000;
const MINIMUM_FRAMES_PER_SAMPLE = 10;
const STREAM_READ = (url: URL): boolean =>
  /\/stream-distribution\/streams\/[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(url.pathname);

/** Counts the resilience lines the page logs, by transition name. */
function countResilienceLines(page: Page): (transition: string) => number {
  const transitions: string[] = [];
  page.on('console', (message) => {
    const [tag, detail] = message.args();
    if (tag === undefined || detail === undefined) return;
    void Promise.all([tag.jsonValue(), detail.jsonValue()])
      .then(([first, second]) => {
        const transition = (second as { transition?: unknown } | null)?.transition;
        if (first === '[resilience]' && typeof transition === 'string') transitions.push(transition);
      })
      .catch((error: unknown) => {
        // The page may still be logging when the test ends; such a line can no longer be read.
        if (!/Test ended|has been closed/.test(String(error))) throw error;
      });
  });
  return (transition) => transitions.filter((name) => name === transition).length;
}

async function openTheLiveWall(page: Page): Promise<void> {
  const wall = readLiveVideoWall();
  await page.getByRole('listitem').filter({ hasText: wall.layoutName }).getByRole('button').click();
  await expect(page.getByTestId('layout-grid')).toBeVisible();
}

async function decodedFrames(page: Page): Promise<number[]> {
  return page.evaluate(() =>
    Array.from(document.querySelectorAll('video')).map((video) =>
      typeof video.getVideoPlaybackQuality === 'function' ? video.getVideoPlaybackQuality().totalVideoFrames : 0,
    ),
  );
}

/** Every tile of the wall has a moving picture: each element's decoded-frame count advances. */
async function expectEveryTileLive(page: Page, tiles: number, timeout: number = RECOVERY_TIMEOUT_MS): Promise<void> {
  await expect
    .poll(
      async () => {
        const first = await decodedFrames(page);
        await page.waitForTimeout(1_000);
        const second = await decodedFrames(page);
        return (
          second.length === tiles &&
          second.every((frames, index) => frames - (first[index] ?? 0) >= MINIMUM_FRAMES_PER_SAMPLE)
        );
      },
      { timeout, message: 'not every tile came back to a moving picture' },
    )
    .toBe(true);
}

test.describe('A WHEP 401 is not a verdict', () => {
  test('one tile refused 401 once comes back to Live on its own, with no reload and no wall-credential state', async ({
    page,
  }) => {
    test.setTimeout(240_000);

    const wall = readLiveVideoWall();
    let refusals = 0;
    let refusedPath: string | null = null;
    const postsByPath = new Map<string, number>();
    let navigations = 0;
    page.on('framenavigated', (frame) => {
      if (frame === page.mainFrame()) navigations += 1;
    });

    await signInToKiosk(page);
    await page.route(WHEP_POST, async (route: Route) => {
      const { pathname } = new URL(route.request().url());
      if (route.request().method() === 'POST') {
        postsByPath.set(pathname, (postsByPath.get(pathname) ?? 0) + 1);
        if (refusals === 0) {
          refusals += 1;
          refusedPath = pathname;
          await route.fulfill({ status: 401, body: 'unauthorized' });
          return;
        }
      }
      await route.continue();
    });

    await openTheLiveWall(page);
    await expect.poll(() => refusals, { message: 'the 401 interception must actually have fired' }).toBe(1);
    const navigationsAtRefusal = navigations;
    await expect
      .poll(() => postsByPath.get(refusedPath ?? '') ?? 0, {
        message: 'the refused tile must POST again on the ladder',
        timeout: RECOVERY_TIMEOUT_MS,
      })
      .toBeGreaterThanOrEqual(2);

    await expect(page.getByText('Access refused')).toHaveCount(0, { timeout: RECOVERY_TIMEOUT_MS });
    await expect(page.getByTestId('wall-credential-state')).toHaveCount(0);
    await expectEveryTileLive(page, wall.cameras.length);

    expect(refusals, 'exactly one refusal was served').toBe(1);
    expect(navigations, 'the wall recovered without a reload').toBe(navigationsAtRefusal);
  });

  test('a wall whose every WHEP POST is refused 401 shows no wall-credential state, calls no token endpoint for it, and returns to Live once admitted', async ({
    page,
  }) => {
    test.setTimeout(240_000);

    const wall = readLiveVideoWall();
    let refusing = true;
    let refusals = 0;
    let tokenCalls = 0;
    const lines = countResilienceLines(page);

    await signInToKiosk(page);
    await page.route(WHEP_POST, async (route: Route) => {
      if (route.request().method() === 'POST' && refusing) {
        refusals += 1;
        await route.fulfill({ status: 401, body: 'unauthorized' });
        return;
      }
      await route.continue();
    });
    // Only calls after the first refusal count: that is when a wall renewal
    // could start, so a routine silent renew earlier cannot inflate it.
    await page.route(TOKEN_ENDPOINT, async (route: Route) => {
      if (refusals > 0) tokenCalls += 1;
      await route.continue();
    });

    await openTheLiveWall(page);
    await expect
      .poll(() => refusals, { message: 'the 401 interception must actually have fired' })
      .toBeGreaterThan(wall.cameras.length - 1);

    await page.waitForTimeout(20_000);

    expect(refusals, 'the ladder kept asking while refused').toBeGreaterThan(wall.cameras.length);
    await expect(page.getByTestId('wall-credential-state')).toHaveCount(0);
    await expect(page.getByText(WALL_NOTICE_TEXT)).toHaveCount(0);
    expect(lines('wall-credential→renewing'), 'no wall renewal is logged').toBe(0);
    expect(tokenCalls, 'no token endpoint call was made for a refusal').toBe(0);

    refusing = false;
    await expectEveryTileLive(page, wall.cameras.length);
    await expect(page.getByText('Access refused')).toHaveCount(0);
  });

  test('a live tile whose stream read is refused 403 reads Access refused, releases its WHEP session, makes no WHEP POST, and comes back when the read is allowed again', async ({
    page,
  }) => {
    test.setTimeout(240_000);

    const wall = readLiveVideoWall();
    let refusing = false;
    let refusedRead: string | null = null;
    let refusedReads = 0;
    const whepPathByRead = new Map<string, string>();
    const postsByPath = new Map<string, number>();
    const deletedPaths: string[] = [];

    await signInToKiosk(page);
    await page.route(STREAM_READ, async (route: Route) => {
      const { pathname } = new URL(route.request().url());
      if (route.request().method() !== 'GET') {
        await route.continue();
        return;
      }
      if (refusing && (refusedRead ?? pathname) === pathname) {
        refusedRead = pathname;
        refusedReads += 1;
        await route.fulfill({ status: 403, contentType: 'application/problem+json', body: '{"title":"FORBIDDEN"}' });
        return;
      }
      const response = await route.fetch();
      const whepUrl = ((await response.json().catch(() => null)) as { whepUrl?: unknown } | null)?.whepUrl;
      if (typeof whepUrl === 'string') whepPathByRead.set(pathname, new URL(whepUrl, page.url()).pathname);
      await route.fulfill({ response });
    });
    await page.route(WHEP_POST, async (route: Route) => {
      if (route.request().method() === 'POST') {
        const { pathname } = new URL(route.request().url());
        postsByPath.set(pathname, (postsByPath.get(pathname) ?? 0) + 1);
      }
      if (route.request().method() === 'DELETE') deletedPaths.push(new URL(route.request().url()).pathname);
      await route.continue();
    });

    await openTheLiveWall(page);
    await expectEveryTileLive(page, wall.cameras.length);

    refusing = true;
    const deletesBeforeRefusal = deletedPaths.length;
    await expect
      .poll(() => refusedReads, { message: 'the 403 interception must actually have fired' })
      .toBeGreaterThan(0);
    const refusedWhepPath = whepPathByRead.get(refusedRead ?? '') ?? null;
    expect(refusedWhepPath, "the refused tile's WHEP path was recorded before the refusal").not.toBeNull();

    await expect(page.getByTestId('camera-viewer-status').filter({ hasText: 'Access refused' })).toHaveCount(1, {
      timeout: 15_000,
    });
    await expect
      .poll(() => deletedPaths.slice(deletesBeforeRefusal).some((path) => path.startsWith(refusedWhepPath ?? '\0')), {
        message: "the refused tile's WHEP session was released with a DELETE",
      })
      .toBe(true);
    const postsAtRefusal = postsByPath.get(refusedWhepPath ?? '') ?? 0;

    await page.waitForTimeout(20_000);

    expect(postsByPath.get(refusedWhepPath ?? '') ?? 0, 'the refused tile made no WHEP POST').toBe(postsAtRefusal);
    await expect(page.getByTestId('wall-credential-state')).toHaveCount(0);

    refusing = false;
    await expect(page.getByTestId('camera-viewer-status').filter({ hasText: 'Access refused' })).toHaveCount(0, {
      timeout: 30_000,
    });
    await expectEveryTileLive(page, wall.cameras.length, 30_000);
  });
});
