import { test, expect } from '@playwright/test';
import { signInToKiosk } from './support/kiosk-session';
import { readLiveVideoWall } from './support/live-video-wall';

const SIXTEEN_BY_NINE = 16 / 9;

for (const { shape, viewport } of [
  { shape: 'flatter', viewport: { width: 1920, height: 600 } },
  { shape: 'taller', viewport: { width: 800, height: 1000 } },
]) {
  test.describe(`a wall whose cells are ${shape} than 16:9`, () => {
    test.use({ viewport });

    test('shows the whole 16:9 picture box, as large as the cell allows', async ({ page }) => {
      const wall = readLiveVideoWall();
      await signInToKiosk(page);
      await page.getByRole('listitem').filter({ hasText: wall.layoutName }).getByRole('button').click();

      const tile = page.getByTestId('layout-tile').first();
      const label = tile.getByTestId('camera-viewer-overlay-label');
      await expect(label).toBeVisible();

      const { cell, picture } = await label.evaluate((element) => {
        const rect = (target: Element) => {
          const { left, top, width, height } = target.getBoundingClientRect();
          return { left, top, width, height };
        };
        return { cell: rect(element.closest('[data-testid="layout-tile"]')!), picture: rect(element.parentElement!) };
      });

      expect(picture.width / picture.height).toBeCloseTo(SIXTEEN_BY_NINE, 1);
      expect(picture.width).toBeCloseTo(Math.min(cell.width, cell.height * SIXTEEN_BY_NINE), 0);
      expect(picture.left - cell.left).toBeCloseTo((cell.width - picture.width) / 2, 0);
      expect(picture.top - cell.top).toBeCloseTo((cell.height - picture.height) / 2, 0);
    });
  });
}

test('the title bar covers no part of a tile', async ({ page }) => {
  const wall = readLiveVideoWall();
  await signInToKiosk(page);
  await page.getByRole('listitem').filter({ hasText: wall.layoutName }).getByRole('button').click();
  const grid = page.getByTestId('layout-grid');
  await expect(grid).toBeVisible();

  const { barBottom, gridTop, gridBottom, screenHeight } = await grid.evaluate((element) => ({
    barBottom: document.querySelector('header')!.getBoundingClientRect().bottom,
    gridTop: element.getBoundingClientRect().top,
    gridBottom: element.getBoundingClientRect().bottom,
    screenHeight: window.innerHeight,
  }));

  expect(gridTop).toBeGreaterThanOrEqual(barBottom);
  expect(gridBottom, 'the wall still fits the screen without scrolling').toBeLessThanOrEqual(screenHeight);
});
