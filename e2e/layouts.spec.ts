import { test, expect, type Request } from '@playwright/test';
import { signInAsOperator } from './support/sign-in';
import { registerCameraViaList } from './support/management-cameras';
import { clickSidebarLink, expectListLoads, openSection } from './support/management-navigation';
import { FIRST_WRITE_TEST_TIMEOUT_MS, FIRST_WRITE_TIMEOUT_MS } from './support/cold-stack';

// ADR-0108 — layouts "read" vertical slice. An operator signs in, opens the
// Layouts surface, and the list loads from the layout-composition service
// *through the API gateway* (ADR-0106). A 401 / 404 / CORS / scope failure
// surfaces the "Could not load layouts" alert, so asserting the heading renders
// with no alert proves the authenticated path: OIDC -> token -> cross-origin
// gateway -> service -> DB.
test('operator opens layouts and the list loads through the gateway', async ({ page }) => {
  await signInAsOperator(page);

  await expectListLoads(page, '/layout-composition/layouts', () => openSection(page, 'Layouts'));
  // The Layouts surface renders and the authenticated GET
  // /layout-composition/layouts succeeded: no error alert.
  await expect(page.getByRole('alert')).toHaveCount(0);
});

// ADR-0108 — layouts "create" write slice against the live Aspire stack. CI runs
// on a fresh, empty DB — the containers are new every run, and `ci.yml` boots
// with `ScenarioSimulator=false` so nothing seeds a catalogue behind us (#2013)
// — so the layout dialog's camera picker and overlay select are empty until we
// seed them. This test therefore registers a camera and publishes an overlay
// first, then creates a layout that references both. A passing run proves the
// authenticated POST /layout-composition/layouts path end to end (Bearer;
// management-web's token names sse.layouts.write explicitly), plus the
// cross-context reads the dialog depends on.
test('operator authors a 2×2 wall referencing a camera and overlay and it appears in the list', async ({ page }) => {
  test.setTimeout(FIRST_WRITE_TEST_TIMEOUT_MS);

  await signInAsOperator(page);

  const stamp = Date.now();
  const cameraName = `E2E Cam ${stamp}`;
  const overlayName = `E2E Overlay ${stamp}`;
  const layoutName = `E2E Layout ${stamp}`;

  // (1) Register a camera so the layout dialog's camera picker is non-empty
  // (the submit button stays disabled while no camera exists).
  await registerCameraViaList(
    page,
    { name: cameraName, url: 'rtsp://10.0.5.50/stream' },
    { timeout: FIRST_WRITE_TIMEOUT_MS },
  );

  // (2) Create an overlay draft, then publish it: the layout dialog only lists
  // *published* overlays (useListOverlaysQuery('Published')).
  await openSection(page, 'Overlays');
  await page.getByRole('button', { name: /new overlay/i }).click();
  await page.locator('#overlay-name').fill(overlayName);
  await page.getByRole('button', { name: /save as draft/i }).click();

  // Publish from the newly created overlay's card so it becomes selectable.
  const overlayCard = page.getByRole('listitem').filter({ hasText: overlayName });
  await expect(overlayCard.getByRole('heading', { name: overlayName })).toBeVisible({
    timeout: FIRST_WRITE_TIMEOUT_MS,
  });
  await overlayCard.getByRole('button', { name: /^publish$/i }).click();
  await expect(overlayCard.getByText(/Published/)).toBeVisible({ timeout: FIRST_WRITE_TIMEOUT_MS });

  // (3) Open Layouts and create a draft referencing the camera and overlay.
  await openSection(page, 'Layouts');

  await page.getByRole('button', { name: /new layout/i }).click();
  await page.locator('#layout-name').fill(layoutName);
  // Author a 2×2 wall (spec 010): pick the grid size, assign the camera to
  // every tile (a camera may be reused across tiles, ADR-0112 §2), and bind
  // the overlay to tile 0. Options render the camera/overlay name as text.
  await page.getByRole('radio', { name: '2×2' }).click();
  for (const tile of [0, 1, 2, 3]) {
    await page.locator(`#tile-${tile}-camera`).selectOption({ label: cameraName });
  }
  await page.locator('#tile-0-overlay').selectOption({ label: overlayName });
  await page.getByRole('button', { name: /save as draft/i }).click();

  // The dialog closes and the new layout chain renders as an <h2>.
  await expect(page.getByRole('heading', { name: layoutName })).toBeVisible({ timeout: FIRST_WRITE_TIMEOUT_MS });
});

// Spec 012 T054 — the lost update, end to end, against the real stack.
//
// Two browser contexts share the same `operator` user: concurrency is
// per-aggregate, not per-user, so a second Keycloak identity would prove
// nothing extra. Both load the Layouts list and therefore both hold the same
// revision version. The first publish moves it; the second is built on a view
// that has since gone, and must be refused rather than silently overwriting.
//
// Before spec 012 both writes committed and the first operator's publish was
// lost with no indication to either of them. That is the regression this
// guards: an assertion on the *absence* of a conflict here would have passed
// on the broken build, so the test asserts the conflict is surfaced.
test('a second operator publishing the same revision is refused, not silently applied', async ({ browser }) => {
  test.setTimeout(FIRST_WRITE_TEST_TIMEOUT_MS);

  const stamp = Date.now();
  const cameraName = `E2E Race Cam ${stamp}`;
  const layoutName = `E2E Race Layout ${stamp}`;

  const first = await browser.newContext();
  const second = await browser.newContext();

  try {
    const pageOne = await first.newPage();
    await signInAsOperator(pageOne);

    // Seed a camera and a draft layout from the first context.
    await registerCameraViaList(
      pageOne,
      { name: cameraName, url: 'rtsp://10.0.5.60/stream' },
      { timeout: FIRST_WRITE_TIMEOUT_MS },
    );

    await clickSidebarLink(pageOne, 'Layouts');
    await pageOne.getByRole('button', { name: /new layout/i }).click();
    await pageOne.locator('#layout-name').fill(layoutName);
    await pageOne.locator('#tile-0-camera').selectOption({ label: cameraName });
    await pageOne.getByRole('button', { name: /save as draft/i }).click();
    await expect(pageOne.getByRole('heading', { name: layoutName })).toBeVisible({ timeout: FIRST_WRITE_TIMEOUT_MS });

    // The second context loads the list *now*, so it holds the same version the
    // first one does. This ordering is the whole test — loading it after the
    // publish below would hand it the current version and prove nothing.
    const pageTwo = await second.newPage();
    await signInAsOperator(pageTwo);
    await clickSidebarLink(pageTwo, 'Layouts');
    const rowTwo = pageTwo.getByRole('listitem').filter({ hasText: layoutName });
    await expect(rowTwo.getByRole('button', { name: /^publish$/i })).toBeVisible();

    // First writer wins.
    const rowOne = pageOne.getByRole('listitem').filter({ hasText: layoutName });
    await rowOne.getByRole('button', { name: /^publish$/i }).click();
    await expect(rowOne.getByText(/Published/)).toBeVisible({ timeout: FIRST_WRITE_TIMEOUT_MS });

    // Second writer is acting on the version it read before that publish.
    await rowTwo.getByRole('button', { name: /^publish$/i }).click();

    // The conflict is surfaced, and the advice is to reload rather than retry —
    // retrying is what replays the stale intent over the first writer.
    const alert = pageTwo.getByRole('alert');
    await expect(alert).toBeVisible();
    await expect(alert).toContainText(/changed|reload|re-read/i);
    await expect(alert).not.toContainText(/try again/i);
  } finally {
    await first.close();
    await second.close();
  }
});

test('operator edits a saved layout draft in place, onto the same revision', async ({ page }) => {
  test.setTimeout(FIRST_WRITE_TEST_TIMEOUT_MS);

  await signInAsOperator(page);

  const stamp = Date.now();
  const cameraName = `E2E Edit Cam ${stamp}`;
  const layoutName = `E2E Layout Edit ${stamp}`;

  await registerCameraViaList(
    page,
    { name: cameraName, url: 'rtsp://10.0.5.93/stream' },
    { timeout: FIRST_WRITE_TIMEOUT_MS },
  );

  await openSection(page, 'Layouts');
  await page.getByRole('button', { name: /new layout/i }).click();
  await page.locator('#layout-name').fill(layoutName);
  await page.locator('#tile-0-camera').selectOption({ label: cameraName });
  await page.getByRole('button', { name: /save as draft/i }).click();
  await expect(page.getByRole('heading', { name: layoutName })).toBeVisible({ timeout: FIRST_WRITE_TIMEOUT_MS });

  const row = page.getByRole('listitem').filter({ hasText: layoutName });
  await expect(row.getByText('v1 · Draft')).toBeVisible();
  await expect(row.getByText('1 tile, 1×1')).toBeVisible();

  const patches: Request[] = [];
  const branches: string[] = [];
  page.on('request', (request) => {
    const url = request.url();
    if (request.method() === 'PATCH' && /\/layouts\/[^/]+\/revisions\/\d+$/.test(url)) {
      patches.push(request);
    }
    if (request.method() === 'POST' && /\/layouts\/[^/]+\/draft$/.test(url)) {
      branches.push(url);
    }
  });

  // The dialog's own read holds a second tile the list row lacks, so only the seed can show it.
  const chainRead = (url: URL) => /\/layouts\/[0-9a-f-]{36}$/.test(url.pathname);
  await page.route(chainRead, async (route) => {
    if (route.request().method() !== 'GET') return route.fallback();
    const response = await route.fetch();
    const layout = await response.json();
    const [draft] = layout.revisions;
    const [tile] = draft.tiles;
    draft.gridCols = 2;
    draft.tiles = [tile, { ...tile, col: tile.col + 1 }];
    return route.fulfill({ response, json: layout });
  });

  await row.getByRole('button', { name: /^edit draft$/i }).click();
  await expect(page.getByRole('dialog')).toBeVisible();
  await expect(page.locator('#layout-name')).toHaveCount(0);
  await expect(page.locator('#tile-1-camera').locator('option:checked')).toHaveText(cameraName);
  await expect(page.locator('#tile-0-camera').locator('option:checked')).toHaveText(cameraName);
  await page.unroute(chainRead);

  // Content wider than the dialog puts part of the designer out of sight, and moving focus scrolls it sideways.
  const hiddenWidth = await page.getByRole('dialog').evaluate((dialog) => dialog.scrollWidth - dialog.clientWidth);
  expect(hiddenWidth).toBe(0);

  await page.getByRole('radio', { name: '1×2' }).click();
  await page.locator('#tile-0-camera').selectOption({ label: cameraName });
  await page.locator('#tile-1-camera').selectOption({ label: cameraName });

  // aria-disabled, not native disabled, while the chain read settles: wait on it so a click is not a silent no-op.
  const saveDraft = page.getByRole('button', { name: /^save draft$/i });
  await expect(saveDraft).toHaveAttribute('aria-disabled', 'false');
  await saveDraft.click();
  await expect(page.getByRole('dialog')).toHaveCount(0, { timeout: FIRST_WRITE_TIMEOUT_MS });

  await expect(row.getByText('2 tiles, 1×2')).toBeVisible({ timeout: FIRST_WRITE_TIMEOUT_MS });
  await expect(row.getByText('v1 · Draft')).toBeVisible();

  expect(patches).toHaveLength(1);
  expect(patches[0]!.url()).toMatch(/\/revisions\/1$/);
  expect((await patches[0]!.allHeaders())['if-match']).toMatch(/^"\d+"$/);
  expect(branches).toHaveLength(0);
  await expect(page.getByRole('alert')).toHaveCount(0);

  await page.reload();
  await expect(row.getByText('2 tiles, 1×2')).toBeVisible({ timeout: FIRST_WRITE_TIMEOUT_MS });
  await expect(page.getByRole('alert')).toHaveCount(0);
});
