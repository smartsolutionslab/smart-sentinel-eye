import { test, expect } from '@playwright/test';
import { signInAsOperator } from './support/sign-in';
import { clickSidebarLink, expectListLoads, openSection } from './support/management-navigation';
import { createOverlayDraft } from './support/management-overlays';
import { FIRST_WRITE_TEST_TIMEOUT_MS, FIRST_WRITE_TIMEOUT_MS } from './support/cold-stack';

// #2365: OverlayGeometryFields always mounts one role="alert" per field now
// (`overlay-geometry-error-${field}`), so a bare `getByRole('alert')` on any
// page showing the geometry panel matches more than one element.
const GEOMETRY_ERROR_TEST_IDS = [
  'overlay-geometry-error-normalizedX',
  'overlay-geometry-error-normalizedY',
  'overlay-geometry-error-normalizedWidth',
  'overlay-geometry-error-normalizedHeight',
];

// ADR-0108 — overlays "read" vertical slice. An operator signs in, opens the
// Overlays surface, and the list loads from the overlay-designer service
// *through the API gateway* (ADR-0106). A 401 / 404 / CORS / scope failure
// surfaces the "Could not load overlays" alert, so asserting the heading renders
// with no alert proves the authenticated path end to end.
test('operator opens overlays and the list loads through the gateway', async ({ page }) => {
  await signInAsOperator(page);

  await expectListLoads(page, '/overlay-designer/overlays', () => openSection(page, 'Overlays'));
  await expect(page.getByRole('alert')).toHaveCount(0);
});

test('operator creates an overlay draft and it appears in the list', async ({ page }) => {
  test.setTimeout(FIRST_WRITE_TEST_TIMEOUT_MS);

  await signInAsOperator(page);

  await openSection(page, 'Overlays');

  // POST /overlay-designer/overlays (Bearer; management-web's token names
  // sse.overlays.write explicitly); the label uses the editor's default.
  await page.getByRole('button', { name: /new overlay/i }).click();
  const name = `E2E Overlay ${Date.now()}`;
  await page.locator('#overlay-name').fill(name);
  await page.getByRole('button', { name: /save as draft/i }).click();

  await expect(page.getByText(name)).toBeVisible({ timeout: FIRST_WRITE_TIMEOUT_MS });
});

// Spec 293 (issue #2342), phase-6 fix (S1) — the White field now resolves
// through `--color-bg-video-inverse: var(--white)` -> `--white: oklch(100%
// 0 0)`, so Chromium's `getComputedStyle` serialises it as `oklch(1 0 0)`,
// not `rgb(255, 255, 255)`: a literal hex/rgb value normalises to
// `rgb(...)`, but a value resolving through `oklch()` keeps that notation
// (verified live) — the rendered pixel is unchanged, only the CSSOM string
// differs.
//
// The literal below is asserted directly, not read back from the token
// (an earlier version of this test probed `--color-bg-video-inverse`'s own
// live value and compared the canvas against *that*). That version could
// not fail if the token's value drifted — the probe and the canvas cite the
// same variable, so they always move together, even if `--color-
// bg-video-inverse` were reassigned to, say, `var(--gray-500)` by mistake.
// A hardcoded expectation is exactly what proves White actually paints
// white, independent of whatever the token currently says.
const WHITE_FIELD_BACKGROUND_COLOR = 'oklch(1 0 0)';

// Spec 234 (issue #2356) US3/FR-008/T002/T005 — the camera-less half of spec
// 147's backdrop selector (`BackdropControls.tsx`), pinned through the real
// console. Characterisation: the White-field backdrop already paints the
// canvas white today (`OverlayEditor.tsx:588`'s `canvasBackgroundStyle`); the
// gap was coverage, not behaviour. The `not.toHaveCSS` assertion before the
// click is the test's own counterfactual (plan.md §5) — an assertion that
// passed regardless of the click would be impossible, since the baseline
// backdrop is the checkerboard, not white.
//
// No save, so no `FIRST_WRITE_*` timeout and no disposable — the teardown's
// `E2E ` pattern is not involved (spec.md §US3).
//
// Deliberately not asserted here: the create page's own `camera-catalog/cameras`
// fetch (spec.md §8) — `e2e/cameras.spec.ts` already covers that path with
// the same authenticated operator, and binding it to this test would fail
// this test for a reason unrelated to what it pins.
test('operator sees the White field backdrop behind the label without a camera', async ({ page }) => {
  await signInAsOperator(page);

  await openSection(page, 'Overlays');

  await page.getByRole('button', { name: /new overlay/i }).click();

  const canvas = page.getByTestId('overlay-editor-canvas');
  // The counterfactual: the baseline backdrop is the checkerboard, not
  // white, so this passes only because nothing has painted White yet.
  await expect(canvas).not.toHaveCSS('background-color', WHITE_FIELD_BACKGROUND_COLOR);

  await page.getByRole('radio', { name: 'White field' }).check();
  await expect(canvas).toHaveCSS('background-color', WHITE_FIELD_BACKGROUND_COLOR);
});

// Spec 293 (issue #2342) T005/T009 — the one thing jsdom cannot prove either
// half of: a real browser's computed style, which resolves var(...) against
// the cascade jsdom never runs. New behaviour, RED (ADR-0139/ADR-0144)
// against unmodified develop: the checkerboard is a fixed literal today, so
// its computed background-image is identical under "dark" and "light" —
// the first assertion below is expected to fail on exactly that. The label
// half (US2, spec §5) is characterisation, not red: overlayLabelStyle.ts's
// literals already produce the same computed value regardless of
// data-theme, because nothing in the DOM reads data-theme for it today —
// this half is expected to pass already and must keep passing afterward,
// unmodified (plan.md §5).
//
// `data-theme` is set directly on `document.documentElement` (plan.md §5's
// "THE <html> CAVEAT" — both apps already put it there in index.html), not
// through any UI control — spec 293 does not add a theme switcher; this is
// the mechanism a future one would drive.
test('the checkerboard follows the theme; the label does not (spec 293)', async ({ page }) => {
  await signInAsOperator(page);

  await openSection(page, 'Overlays');

  await page.getByRole('button', { name: /new overlay/i }).click();

  const canvas = page.getByTestId('overlay-editor-canvas');
  // The label surface is `overlay-editor-preview`'s parent, the same
  // traversal OverlayLabelParity.test.tsx uses (spec 146) — the `<span>`
  // itself carries no background/colour of its own.
  const label = page.getByTestId('overlay-editor-preview');

  async function setTheme(theme: string) {
    await page.evaluate((value) => {
      document.documentElement.dataset.theme = value;
    }, theme);
  }

  async function readCanvasGradient(): Promise<string> {
    return canvas.evaluate((element) => getComputedStyle(element).backgroundImage);
  }

  async function readLabelSurface(): Promise<{ background: string; color: string }> {
    return label.evaluate((element) => {
      const surface = element.parentElement!;
      const computed = getComputedStyle(surface);
      return { background: computed.backgroundColor, color: computed.color };
    });
  }

  await setTheme('dark');
  const darkGradient = await readCanvasGradient();
  const darkLabel = await readLabelSurface();

  await setTheme('light');
  const lightGradient = await readCanvasGradient();
  const lightLabel = await readLabelSurface();

  await setTheme('high-contrast');
  const highContrastLabel = await readLabelSurface();

  // US1 — the checkerboard's colours are --color-border-subtle/
  // --color-bg-elevated, which the light theme redeclares (tokens.css), so
  // the rendered gradient differs between the two themes.
  expect(lightGradient).not.toBe(darkGradient);

  // US2 — --color-bg-label/--color-fg-on-label are content roles, pinned in
  // :root only (spec §5); no theme block may redeclare them, so the label's
  // computed surface is byte-identical across all three.
  expect(lightLabel).toEqual(darkLabel);
  expect(highContrastLabel).toEqual(darkLabel);
});

// Spec 151 (issue #2346) T002 — the one thing jsdom cannot prove
// (spec.md §Precision, §Independent end-to-end test procedure step 11): a
// typed percentage survives real form submission and the double -> decimal
// boundary to the server exactly — the client-side /100-vs-quantize
// discrimination is `OverlayGeometryFields.test.tsx`'s job (24.87 does not
// discriminate the two; it is used here only as an ordinary value). There is
// no re-open of the created overlay — this test only exercises the create
// page — so the read-back is a gateway call, not a re-open.
test('operator types an exact geometry and the saved overlay carries it through the gateway', async ({ page }) => {
  test.setTimeout(FIRST_WRITE_TEST_TIMEOUT_MS);

  // Origin taken from a real gateway request, never hardcoded — the gateway
  // is reached through Aspire's proxied endpoint, so a fixed port is a
  // different origin as far as CORS and the token's audience are concerned.
  const gatewayRequest = page.waitForRequest((request) => /\/overlay-designer\//.test(request.url()));

  await signInAsOperator(page);

  await openSection(page, 'Overlays');

  const origin = new URL((await gatewayRequest).url()).origin;
  // management-web sets no `userStore` in apps/management-web/src/app/auth.ts
  // (unlike apps/kiosk-web, which opts into `window.localStorage` explicitly),
  // so oidc-client-ts falls back to its default, sessionStorage. Reading
  // localStorage here — the pattern every kiosk spec uses because kiosk-web
  // genuinely is in localStorage — silently returns '', and every kiosk
  // helper this was copied from is a kiosk spec for exactly that reason.
  const token = await page.evaluate(() => {
    const key = Object.keys(window.sessionStorage).find((candidate) => candidate.startsWith('oidc.user:'));
    const user = JSON.parse(window.sessionStorage.getItem(key ?? '') ?? '{}') as Record<string, string>;
    return user['access_token'] ?? '';
  });
  expect(token, 'the operator should be holding an access token').not.toBe('');

  await page.getByRole('button', { name: /new overlay/i }).click();

  // FR-001/FR-003 — a percent field, type="text", reached by its visible
  // label, not by dragging. Tab commits the draft (FR-004's blur path).
  await page.getByLabel('Left', { exact: true }).fill('24.87');
  await page.keyboard.press('Tab');
  await page.getByLabel('Width', { exact: true }).fill('50');
  await page.keyboard.press('Tab');

  // FR-005/FR-006 — an exact, in-range value is accepted outright; nothing
  // on the panel refuses it. Scoped, not a bare role query (#2365):
  // OverlayGeometryFields always mounts four role="alert" regions now, one
  // per field, empty when clear — present-with-empty-text, not absent.
  for (const testId of GEOMETRY_ERROR_TEST_IDS) {
    await expect(page.getByTestId(testId)).toHaveText('');
  }

  // The teardown's DISPOSABLE pattern (archive-e2e-overlays.teardown.ts) matches
  // "E2E " (space), not "E2E-" — every other disposable in this suite uses the
  // space form, and a hyphen here would leave one orphan draft per CI run.
  const name = `E2E Geometry ${Date.now()}`;
  await page.locator('#overlay-name').fill(name);
  await page.getByRole('button', { name: /save as draft/i }).click();

  await expect(page.getByText(name)).toBeVisible({ timeout: FIRST_WRITE_TIMEOUT_MS });

  const overlays = await page.evaluate(
    async ([gatewayOrigin, accessToken]) => {
      const response = await fetch(`${gatewayOrigin}/overlay-designer/overlays`, {
        headers: { Authorization: `Bearer ${accessToken}` },
      });
      return (await response.json()) as {
        chains: { name: string; revisions: { elements: { normalizedX: number; normalizedWidth: number }[] }[] }[];
      };
    },
    [origin, token] as const,
  );

  const saved = overlays.chains.find((chain) => chain.name === name);
  expect(saved, `the saved overlay "${name}" should be readable back through the gateway`).toBeTruthy();
  const label = saved!.revisions[0]!.elements[0]!;
  // Exactly 0.2487 through the double -> decimal boundary, not merely close.
  expect(label.normalizedX).toBe(0.2487);
  expect(label.normalizedWidth).toBe(0.5);
});

// Spec 152 T007, US1 — the issue's literal scenario. Every component test in
// this feature mocks the API hooks, so it is exactly how
// `useEditDraftOverlayRevisionMutation` stayed exported and uncalled for four
// specs (see spec 152 "Independent end-to-end test procedure"). Only this
// level proves the PATCH leaves the browser, crosses the gateway, and is
// answered 200 — the same PATCH /overlay-designer/overlays/{id}/revisions/1
// carrying If-Match that OverlayEditorDialog.test.tsx asserts is built from a
// server re-read, not client arithmetic (FR-011/FR-012).
test('operator edits a saved draft in place, onto the same revision', async ({ page }) => {
  test.setTimeout(FIRST_WRITE_TEST_TIMEOUT_MS);

  await signInAsOperator(page);

  await openSection(page, 'Overlays');

  const name = `E2E Edit ${Date.now()}`;
  await createOverlayDraft(page, name);

  // Before this spec the row offers only Publish and Discard draft — this is
  // the observable that fails on develop.
  const row = page.getByRole('listitem').filter({ hasText: name });
  await row.getByRole('button', { name: /^edit draft$/i }).click();

  // Spec 305 (#2350): a route, not a modal — Edit draft lands on the
  // revision's own edit URL, with no element with role "dialog" anywhere.
  await expect(page).toHaveURL(/\/overlays\/[^/]+\/revisions\/1\/edit$/);
  await expect(page.getByRole('dialog')).toHaveCount(0);
  await expect(page.getByLabel(/^name$/i)).toHaveCount(0);
  const textField = page.getByTestId('overlay-editor-text');
  await textField.fill('E2E Edited');
  // Spec 160 (issue #2387) §11 A3. Save is `aria-disabled` (spec 160
  // FR-001), not natively `disabled`, while the chain read that gates it is
  // still settling. Playwright 1.62's click actionability DOES treat
  // `aria-disabled="true"` as "not enabled" for a `role="button"` element
  // (pinned playwright-core@1.62.1's `getAriaDisabled`, verified below at
  // :232-248 against a 614-retry hang on a bare fixture) — so an unforced
  // click here would already wait rather than silently no-op. This explicit
  // wait is kept anyway: it fails fast with a clear "attribute still true"
  // message instead of polling a plain click to `FIRST_WRITE_TIMEOUT_MS`.
  const saveDraftButton = page.getByRole('button', { name: /^save draft$/i });
  await expect(saveDraftButton).toHaveAttribute('aria-disabled', 'false');
  await saveDraftButton.click();

  // FR-004: Save success navigates back to the list.
  await expect(page).toHaveURL(/\/overlays$/, { timeout: FIRST_WRITE_TIMEOUT_MS });

  // Same revision, not a new one: the badge still reads v1 · Draft.
  await expect(row.getByText('E2E Edited')).toBeVisible({ timeout: FIRST_WRITE_TIMEOUT_MS });
  await expect(row.getByText('v1 · Draft')).toBeVisible();
});

// Spec 154 (issue #2347) T010, US1 — step-wise undo/redo, observed in a real
// browser against the real stack. New behaviour, RED (ADR-0139/ADR-0144):
// `overlay-editor-label` and the Left field already exist on `develop`
// (spec 149, spec 151), so this fails at "press Ctrl+Z" — there is no Undo
// control yet and Ctrl+Z does nothing — not on a selector that cannot
// resolve at all. Modelled on "operator edits a saved draft in place"
// above, including `FIRST_WRITE_TEST_TIMEOUT_MS`. Only what jsdom cannot
// prove is exercised here — a real mouse drag through react-rnd and a real
// `Ctrl+Z` reaching the page — the coalescing algebra itself is
// `OverlayEditorUndo.test.tsx`'s job.
test('operator drags a label, undoes it, and undoes back to the saved geometry', async ({ page }) => {
  test.setTimeout(FIRST_WRITE_TEST_TIMEOUT_MS);

  await signInAsOperator(page);

  await openSection(page, 'Overlays');

  const name = `E2E Undo ${Date.now()}`;
  await createOverlayDraft(page, name);

  const row = page.getByRole('listitem').filter({ hasText: name });
  await row.getByRole('button', { name: /^edit draft$/i }).click();
  await expect(page).toHaveURL(/\/overlays\/[^/]+\/revisions\/1\/edit$/);

  // Step 2 — the value the page opened with, read back from the field
  // rather than assumed, so the test pins whatever DEFAULT_INPUT actually
  // is today.
  const leftField = page.getByLabel('Left', { exact: true });
  const savedLeft = await leftField.inputValue();

  // Step 3 — a real mouse drag on the label, through react-rnd. No test id
  // exists for "drop the label 150px right, 60px down"; the drag is driven
  // by mouse position, exactly as an operator's would be.
  const label = page.getByTestId('overlay-editor-label');
  const box = await label.boundingBox();
  if (box === null) {
    throw new Error('the overlay label should have a bounding box once the dialog has rendered');
  }
  await page.mouse.move(box.x + box.width / 2, box.y + box.height / 2);
  await page.mouse.down();
  await page.mouse.move(box.x + box.width / 2 + 150, box.y + box.height / 2 + 60, { steps: 10 });
  await page.mouse.up();

  await expect(leftField).not.toHaveValue(savedLeft);

  // Step 4 — Ctrl+Z, with focus inside the editor but not necessarily on the
  // field itself (FR-007: the binding is on the editor's root, not
  // conditioned on the event target).
  await label.click();
  await page.keyboard.press('Control+z');

  // Step 5 — the field reads its step-2 value again.
  await expect(leftField).toHaveValue(savedLeft);

  // Step 6 — Ctrl+Z until the Undo control refuses. One drag is one step, so
  // this is already true; pressed again to pin Decision 5's "further presses
  // change nothing" as well as reaching the floor in the first place.
  //
  // `aria-disabled`, not the native `disabled` attribute (phase 6 review
  // finding): a browser blurs a focused element the instant it becomes
  // natively disabled, so reaching the floor *by mouse* would push focus to
  // `<body>` — outside the editor root — and `Ctrl+Z` would stop working
  // until the operator clicked back in. jsdom does not implement
  // blur-on-disable, so only a real browser can prove this; that is exactly
  // what this test is for.
  const undoButton = page.getByRole('button', { name: /^undo$/i });
  await expect(undoButton).toHaveAttribute('aria-disabled', 'true');
  // Not `toBeEnabled()`: Playwright's own `getAriaDisabled` (pinned
  // playwright-core@1.62.1) is `isNativelyDisabled(el) || hasExplicitAriaDisabled(el)`
  // for a `role="button"` element, so `aria-disabled="true"` alone makes
  // `toBeEnabled()` fail regardless of the native `disabled` property —
  // confirmed against a bare `<button aria-disabled="true">` fixture with no
  // app code, so no implementation of this design can satisfy both
  // assertions at once. `toBeDisabled()` would be no better the other way:
  // it passes on `aria-disabled` alone even if the native property regressed
  // to `true`, which is exactly the regression this test exists to catch.
  // Both properties are read directly instead of through either matcher. The
  // element is cast through `unknown` to a structural `{ disabled: boolean }`
  // rather than typed `HTMLButtonElement` — `eslint.config.js`'s `e2e/**`
  // globals declare `document`/`window`/`Element` but not the per-tag DOM
  // lib types, and widening that list to reach green is the gate-weakening
  // ADR-0144 rules out; routing around it here is the same call already
  // made for `apps/shared` and `apps/management-web`'s own eslint configs.
  expect(await undoButton.evaluate((el) => (el as unknown as { disabled: boolean }).disabled)).toBe(false);
  await undoButton.focus();
  expect(await undoButton.evaluate((el) => document.activeElement === el)).toBe(true);

  // A mouse click on the refused control — not the keyboard shortcut — must
  // still no-op: aria-disabled does not stop the browser from dispatching
  // the click, so the handler itself has to refuse.
  //
  // `force: true` — the same `getAriaDisabled` function behind the
  // `toBeEnabled()` fix above (`4d3b7c95`) also gates `locator.click()`'s
  // actionability pre-check, but here as a wait rather than a failure:
  // `aria-disabled="true"` never becomes `false` at the floor, so an
  // unforced click polls "element is not enabled" until
  // `FIRST_WRITE_TEST_TIMEOUT_MS` (300 s) fires — reproduced on a live
  // stack, 614+ retries, the exact shape of the CI hang this comment
  // replaces. `force: true` skips the pre-check and still dispatches a real
  // mouse click at the element's point, which is what this step is for.
  // Scoped to this one call — every other `.click()` on this button (there
  // is none while it is genuinely enabled in this file) should stay
  // unforced, since an unforced click is the thing that would actually
  // catch the button wrongly staying `aria-disabled` mid-sequence.
  await undoButton.click({ force: true });
  await expect(leftField).toHaveValue(savedLeft);
  const activeElementTag = await page.evaluate(() => document.activeElement?.tagName ?? null);
  expect(activeElementTag, 'focus should stay on a real control, not fall out to <body>').not.toBe('BODY');

  await page.keyboard.press('Control+z');

  // Step 7 — the label is back at the saved geometry.
  await expect(leftField).toHaveValue(savedLeft);
});

// Spec 160 (issue #2387) US1 — the one thing jsdom cannot prove
// (`OverlayEditorDialogSaveGate.test.tsx`'s doc comment): jsdom does not
// implement the browser's disable-blur ("focus fixup") algorithm, so a
// vitest assertion on `document.activeElement` can never fail there
// regardless of whether Save uses `aria-disabled` or native `disabled`. This
// repo already answered the identical question for a structurally identical
// control — the Undo button test above (spec 154, :213-220) — and this test
// carries the claim here for the same reason.
//
// New behaviour, RED (ADR-0139/ADR-0144) against unmodified `develop`: Save
// is rendered natively `disabled`, so the instant the edit mutation goes
// pending a real browser drops focus to `<body>` and it never returns —
// Radix's FocusScope cannot rescue a disable-blur (`relatedTarget: null` on
// the `focusout`, and its MutationObserver watches `childList`/`subtree`,
// never `attributes`, spec.md §1.1).
//
// Two browser contexts sharing one overlay, modelled on
// `e2e/layouts.spec.ts`'s "a second operator publishing the same revision is
// refused" test: the second context opens the editor on the version the
// first is about to move past, so its own Save is the one that earns the
// 409.
test('a stale-version conflict does not cost the keyboard operator their place at Save', async ({ browser }) => {
  test.setTimeout(FIRST_WRITE_TEST_TIMEOUT_MS);

  const name = `E2E Save Focus ${Date.now()}`;

  const first = await browser.newContext();
  const second = await browser.newContext();

  try {
    const pageOne = await first.newPage();
    await signInAsOperator(pageOne);
    await clickSidebarLink(pageOne, 'Overlays');
    await createOverlayDraft(pageOne, name);

    // The second context opens the editor *now*, before the first writer's
    // edit lands, so it holds the version that edit is about to supersede.
    // Opening it after would hand it the current version and prove nothing —
    // the same ordering the layouts conflict test uses.
    const pageTwo = await second.newPage();
    await signInAsOperator(pageTwo);
    await clickSidebarLink(pageTwo, 'Overlays');
    const rowTwo = pageTwo.getByRole('listitem').filter({ hasText: name });
    await expect(rowTwo.getByRole('button', { name: /^edit draft$/i })).toBeVisible({
      timeout: FIRST_WRITE_TIMEOUT_MS,
    });
    await rowTwo.getByRole('button', { name: /^edit draft$/i }).click();
    // Spec 305 (#2350): a route, not a modal.
    await expect(pageTwo).toHaveURL(/\/overlays\/[^/]+\/revisions\/1\/edit$/);
    // Accessible-name pattern, not a plain `/^save draft$/i`: this page's
    // submit button relabels itself `Saving…` for exactly as long as
    // `isLoading` is true (`OverlayDraftForm.tsx`) — the PATCH-pending
    // window this test exists to observe. A locator that only matches the
    // settled label resolves to nothing during that window, so a retrying
    // assertion built on it silently skips past the window instead of
    // sampling inside it. Still Save-specific within this page: neither
    // `Cancel` nor create mode's `Save as draft` matches either branch.
    const saveButtonTwo = pageTwo.getByRole('button', { name: /^(save draft|saving…)$/i });
    // Phase-6 finding 2 (issue #2387): the page renders on its first frame,
    // before its own chain GET has answered — unsynchronised with the first
    // writer's PATCH below. If that GET lands after the first writer's edit
    // (a slow first read against a cold OverlayDesigner, exactly what
    // `FIRST_WRITE_TIMEOUT_MS` exists for), pageTwo mounts holding the
    // version the first writer is about to move past, but its own read then
    // answers with the already-updated chain — no 409 is ever raised, and
    // this test fails 300s later at `alertTwo` below, reading like a product
    // bug rather than a race. Save is gated on `currentChain === undefined`
    // (`OverlayDraftForm.tsx`), so waiting for the gate to open here — the
    // same idiom as :153, just stronger (finding 4) — pins "pageTwo's own
    // chain read has landed" before the first writer is allowed to move the
    // version out from under it.
    await expect(saveButtonTwo).toHaveAttribute('aria-disabled', 'false');

    // The first writer moves the version out from under the second.
    const rowOne = pageOne.getByRole('listitem').filter({ hasText: name });
    await rowOne.getByRole('button', { name: /^edit draft$/i }).click();
    await expect(pageOne).toHaveURL(/\/overlays\/[^/]+\/revisions\/1\/edit$/);
    // Before the first read lands the editor drops input, and the save would carry the unchanged draft.
    const saveButtonOne = pageOne.getByRole('button', { name: /^save draft$/i });
    await expect(saveButtonOne).toHaveAttribute('aria-disabled', 'false');
    await pageOne.getByTestId('overlay-editor-text').fill('E2E First Writer');
    await saveButtonOne.click();
    await expect(pageOne).toHaveURL(/\/overlays$/);

    // Slow only the second context's PATCH, so the pending window is
    // observable rather than a single-frame flicker on a warm local stack —
    // `system-variables.spec.ts`'s pattern. The chain re-read GET is a
    // different path (`/{id}`, no `/revisions/`), so it is untouched by this
    // route — delaying it too would make its own in-flight window
    // unobservable for the identical reason that file discriminates by
    // method.
    // Phase-6 finding 3 (issue #2387, nit): doubles as the counter that
    // proves the implicit-submission check below fired no second PATCH —
    // reusing this route handler rather than a separate `page.on('request')`
    // listener, since it already isolates the one PATCH this test cares
    // about from the chain re-read GET on the same resource.
    let patchRequestCount = 0;
    await pageTwo.route(
      (url) => /\/overlay-designer\/overlays\/[^/]+\/revisions\/\d+$/.test(url.pathname),
      async (route) => {
        if (route.request().method() !== 'PATCH') return route.fallback();
        patchRequestCount += 1;
        await new Promise((resolve) => setTimeout(resolve, 1000));
        await route.continue();
      },
    );

    // Programmatic focus, not a real Tab traversal: the mechanism under test
    // (a browser un-focusing a control the instant it natively disables)
    // does not care how the control became focused, only that it was —
    // spec.md §8.1 step 3's own parenthetical ("a click would focus it
    // anyway; tabbing proves the keyboard path" — this proves the same thing
    // more directly, without depending on the form's current tab order).
    await pageTwo.getByTestId('overlay-editor-text').fill('E2E Second Writer');
    await saveButtonTwo.focus();
    await expect(saveButtonTwo).toBeFocused();
    await pageTwo.keyboard.press('Enter');

    // The PATCH is now in flight (held by the route above). This is the
    // assertion that must be RED on unmodified `develop`: real browser, real
    // native `disabled`, real blur to `<body>`.
    await expect(saveButtonTwo).toBeFocused();
    await expect(saveButtonTwo).toHaveAttribute('aria-disabled', 'true');

    // Phase-6 finding 3 (issue #2387, nit): the one real regression risk in
    // this whole change is `aria-disabled` restoring the browser's implicit
    // form submission — Enter pressed in a text field, not on Save itself.
    // No test anywhere exercises that real browser algorithm (user-event's
    // "Enter" simulates it as a synthetic click on Save, and every keyboard
    // press in this file so far has had focus ON Save, which is also a
    // button activation). Deliberately exercised HERE, in the PATCH-in-flight
    // window the route above holds open for a full second, rather than after
    // the conflict lands below: the chain re-read that reopens the gate
    // post-conflict is not itself throttled (see the route's own comment
    // below), so on a warm local stack it can settle before this line runs,
    // making that window an unreliable place to prove a negative. `isLoading`
    // alone already makes `saveBlocked` true for this whole second,
    // independent of the chain, which is what makes this window safe to
    // assert against.
    //
    // `press` focuses its own target first, which would otherwise break
    // every focus-stayed-on-Save assertion below — restored explicitly
    // rather than left to whatever the next assertion happens to require,
    // since Save regaining focus is not this check's claim to make.
    const patchRequestCountBeforeEnter = patchRequestCount;
    await pageTwo.getByTestId('overlay-editor-text').press('Enter');
    await expect(saveButtonTwo).toHaveAttribute('aria-disabled', 'true');
    await saveButtonTwo.focus();
    await expect(saveButtonTwo).toBeFocused();

    // The conflict lands and the chain re-read starts. Scoped (#2365): a bare
    // role query now also matches OverlayGeometryFields' four (empty) regions.
    const alertTwo = pageTwo.getByTestId('chain-recovery-alert');
    await expect(alertTwo).toBeVisible({ timeout: FIRST_WRITE_TIMEOUT_MS });
    await expect(saveButtonTwo).toBeFocused();

    // Phase-6 finding 2 (issue #2387, third review round): re-asserted HERE,
    // not synchronously right after `press('Enter')` above. The counter
    // increments inside this test's own route handler, which only runs
    // after the renderer's submit -> interception -> CDP round trip, while
    // `press()` resolves as soon as the key events are dispatched — a
    // regressed implicit submission's second PATCH could easily still be
    // in flight (or not yet even requested) the instant `press()` returns,
    // so a check made there could pass while the regression is real. The
    // `await expect(...).toBeVisible(...)` above already forced a wait of
    // at least the intercepted route's own one-second hold (the FIRST
    // writer's PATCH is what that alert is waiting on), which is ample time
    // for a wrongly-fired second PATCH to have reached this same route and
    // bumped the counter — so this reassertion, unlike the one it replaces,
    // cannot pass merely because it ran too early to see the harm.
    expect(patchRequestCount).toBe(patchRequestCountBeforeEnter);

    // The re-read answers with the corrected version; Save re-opens, still
    // under the operator's finger.
    await expect(saveButtonTwo).toHaveAttribute('aria-disabled', 'false', {
      timeout: FIRST_WRITE_TIMEOUT_MS,
    });
    await expect(saveButtonTwo).toBeFocused();

    // Pressing it again must not overwrite the first writer's draft.
    const refusedAgain = pageTwo.waitForResponse((response) => response.request().method() === 'PATCH');
    await pageTwo.keyboard.press('Enter');
    expect((await refusedAgain).status()).toBe(409);
    await expect(saveButtonTwo).toBeFocused();

    // Reload shows the first writer's draft, and a save from there goes through.
    await alertTwo.getByRole('button', { name: 'Reload' }).click();
    await pageTwo.getByRole('button', { name: 'Discard and reload' }).click();
    const textTwo = pageTwo.getByTestId('overlay-editor-text');
    await expect(textTwo).toHaveValue('E2E First Writer', { timeout: FIRST_WRITE_TIMEOUT_MS });
    await textTwo.fill('E2E Second Writer');
    await expect(saveButtonTwo).toHaveAttribute('aria-disabled', 'false');
    await saveButtonTwo.focus();
    await pageTwo.keyboard.press('Enter');
    await expect(pageTwo).toHaveURL(/\/overlays$/, { timeout: FIRST_WRITE_TIMEOUT_MS });
  } finally {
    await first.close();
    await second.close();
  }
});

// Spec 256 (issue #2366) T002 — the one thing jsdom cannot prove
// (spec.md §1, plan.md §4.1): a real pointer click is a `mousedown` +
// `mouseup` pair, and `OverlayGeometryFields.tsx`'s blur-commit (spec 151
// FR-004) mounts a `role="alert"` as a new sibling above the Save button,
// which moves it between the two events — the `mouseup` lands on empty
// space and no `click` is ever dispatched to Save. Playwright's `click()`
// waits for the element to be stable and then presses and releases at a
// single point, exactly the pair the defect needs, so these reproduce the
// bug rather than approximate it (unlike `fireEvent.click`, which jsdom
// cannot lay out and so cannot move a target under). New behaviour, RED
// (ADR-0139/ADR-0144) against unmodified `develop`: (1) and (2) below are
// expected to time out waiting for the overlay's name to reach the list —
// the single click never reaches the form — and (3)/(4) are expected to
// report a differing Save button `y`.
//
// The refusal used throughout is a **size** message (Width, `0`), never
// "Enter a number." — the size message wraps to several lines in the
// dialog's `max-w-md` four-column row (spec.md §3.1), so the shift the
// mousedown/mouseup race needs is not marginal.
test('operator saves through a single click while Width holds a refused draft (spec 256, issue #2366)', async ({
  page,
}) => {
  test.setTimeout(FIRST_WRITE_TEST_TIMEOUT_MS);

  const gatewayRequest = page.waitForRequest((request) => /\/overlay-designer\//.test(request.url()));

  await signInAsOperator(page);

  await openSection(page, 'Overlays');

  const origin = new URL((await gatewayRequest).url()).origin;
  const token = await page.evaluate(() => {
    const key = Object.keys(window.sessionStorage).find((candidate) => candidate.startsWith('oidc.user:'));
    const user = JSON.parse(window.sessionStorage.getItem(key ?? '') ?? '{}') as Record<string, string>;
    return user['access_token'] ?? '';
  });
  expect(token, 'the operator should be holding an access token').not.toBe('');

  await page.getByRole('button', { name: /new overlay/i }).click();

  const name = `E2E Race Refused ${Date.now()}`;
  await page.locator('#overlay-name').fill(name);

  // Left in a refused state, focus not moved away by Tab/Enter — the
  // operator's next pointer action is what commits and blurs it.
  await page.getByLabel('Width', { exact: true }).fill('0');

  // One click: mousedown blurs Width (committing the refused draft and
  // mounting the alert), mouseup must still land on Save.
  await page.getByRole('button', { name: /save as draft/i }).click();

  await expect(page.getByText(name)).toBeVisible({ timeout: FIRST_WRITE_TIMEOUT_MS });

  const overlays = await page.evaluate(
    async ([gatewayOrigin, accessToken]) => {
      const response = await fetch(`${gatewayOrigin}/overlay-designer/overlays`, {
        headers: { Authorization: `Bearer ${accessToken}` },
      });
      return (await response.json()) as {
        chains: { name: string; revisions: { elements: { normalizedWidth: number }[] }[] }[];
      };
    },
    [origin, token] as const,
  );

  const saved = overlays.chains.find((chain) => chain.name === name);
  expect(saved, `the saved overlay "${name}" should be readable back through the gateway`).toBeTruthy();
  // Spec 151 FR-010 — a refused draft is not emitted; the last committed
  // value (DEFAULT_INPUT's 0.3) is the truth, exactly as today's *second*
  // click already saves. This spec makes click one behave like click two.
  expect(saved!.revisions[0]!.elements[0]!.normalizedWidth).toBe(0.3);
});

test('operator saves a valid, off-edge commit through a single click (spec 256, issue #2366)', async ({ page }) => {
  test.setTimeout(FIRST_WRITE_TEST_TIMEOUT_MS);

  const gatewayRequest = page.waitForRequest((request) => /\/overlay-designer\//.test(request.url()));

  await signInAsOperator(page);

  await openSection(page, 'Overlays');

  const origin = new URL((await gatewayRequest).url()).origin;
  const token = await page.evaluate(() => {
    const key = Object.keys(window.sessionStorage).find((candidate) => candidate.startsWith('oidc.user:'));
    const user = JSON.parse(window.sessionStorage.getItem(key ?? '') ?? '{}') as Record<string, string>;
    return user['access_token'] ?? '';
  });
  expect(token, 'the operator should be holding an access token').not.toBe('');

  await page.getByRole('button', { name: /new overlay/i }).click();

  const name = `E2E Race Advisory ${Date.now()}`;
  await page.locator('#overlay-name').fill(name);

  // Accepted, but off-edge — Left 90 with the default 30%-wide box clips the
  // right edge and raises the non-blocking advisory (FR-012), which also
  // grows the always-mounted status span. Left unblurred: the click itself
  // commits it.
  await page.getByLabel('Left', { exact: true }).fill('90');

  await page.getByRole('button', { name: /save as draft/i }).click();

  await expect(page.getByText(name)).toBeVisible({ timeout: FIRST_WRITE_TIMEOUT_MS });

  const overlays = await page.evaluate(
    async ([gatewayOrigin, accessToken]) => {
      const response = await fetch(`${gatewayOrigin}/overlay-designer/overlays`, {
        headers: { Authorization: `Bearer ${accessToken}` },
      });
      return (await response.json()) as {
        chains: { name: string; revisions: { elements: { normalizedX: number }[] }[] }[];
      };
    },
    [origin, token] as const,
  );

  const saved = overlays.chains.find((chain) => chain.name === name);
  expect(saved, `the saved overlay "${name}" should be readable back through the gateway`).toBeTruthy();
  expect(saved!.revisions[0]!.elements[0]!.normalizedX).toBe(0.9);
});

// The mechanism, observed directly (spec.md §5 scenario 3): no save
// involved, so no disposable and no `FIRST_WRITE_*` budget — the teardown's
// `E2E ` pattern is not implicated (mirrors the White-field backdrop test's
// reasoning above).
test('a refusal message appearing on blur does not move the Save button (spec 256, issue #2366)', async ({ page }) => {
  await signInAsOperator(page);

  await openSection(page, 'Overlays');

  await page.getByRole('button', { name: /new overlay/i }).click();

  const widthField = page.getByLabel('Width', { exact: true });
  // Settle the scroll before the `before` snapshot, exactly as the sibling
  // "the advisory appearing and clearing..." test does for Left (comment
  // there): the dialog already overflows `max-h-[90vh]` at this viewport, so
  // `fill()`'s actionability check would otherwise scroll Width into view on
  // the *next* line, moving every element's absolute position by the scroll
  // delta between this snapshot and the next. That was the real cause of the
  // sub-pixel `before`/`after` mismatch this test used to tolerate — not
  // Tailwind's rem-based layout — confirmed live: adding this call makes the
  // delta exactly 0 across six repeated runs (previously 0-0.84px, no fixed
  // value). Root cause fixed; equality restored.
  await widthField.scrollIntoViewIfNeeded();
  await widthField.fill('0');

  const saveButton = page.getByRole('button', { name: /save as draft/i });
  const before = await saveButton.boundingBox();
  if (before === null) {
    throw new Error('the Save button should have a bounding box once the dialog has rendered');
  }

  await widthField.blur();

  // Scoped, not a bare role query (#2365): OverlayGeometryFields always
  // mounts four role="alert" regions now, and the claim here is specifically
  // that Width's own carries the refusal text, not merely that some alert
  // somewhere is visible.
  await expect(page.getByTestId('overlay-geometry-error-normalizedWidth')).toHaveText(
    'Width must be greater than 0% and at most 100%.',
  );
  const after = await saveButton.boundingBox();
  if (after === null) {
    throw new Error('the Save button should still have a bounding box after the refusal renders');
  }
  expect(after.y).toBe(before.y);

  await page.getByRole('button', { name: /^cancel$/i }).click();
});

test('the advisory appearing and clearing does not move the Save button (spec 256, issue #2366)', async ({ page }) => {
  await signInAsOperator(page);

  await openSection(page, 'Overlays');

  await page.getByRole('button', { name: /new overlay/i }).click();

  const leftField = page.getByLabel('Left', { exact: true });
  const saveButton = page.getByRole('button', { name: /save as draft/i });
  const advisory = page.getByTestId('overlay-geometry-advisory');

  // The dialog's own content already exceeds `max-h-[90vh]` at this
  // viewport (Dialog.tsx's documented, deliberate overflow-y-auto), so
  // Left starts below the fold. `fill()`'s actionability check would
  // scroll it into view on the *next* line, moving every element's
  // absolute position by the scroll delta — indistinguishable from a real
  // layout shift if that scroll lands between this snapshot and the next.
  // Settling it here, before `before` is captured, matches the sibling
  // "a refusal message..." test above, whose own first fill (on Width)
  // incidentally does the same thing before its own `before` snapshot.
  await leftField.scrollIntoViewIfNeeded();

  const before = await saveButton.boundingBox();
  if (before === null) {
    throw new Error('the Save button should have a bounding box once the dialog has rendered');
  }

  await leftField.fill('90');
  await leftField.blur();

  await expect(advisory).toContainText('clipped');
  const afterAdvisoryShown = await saveButton.boundingBox();
  if (afterAdvisoryShown === null) {
    throw new Error('the Save button should still have a bounding box after the advisory renders');
  }
  expect(afterAdvisoryShown.y).toBe(before.y);

  await leftField.fill('10');
  await leftField.blur();

  await expect(advisory).toHaveText('');
  const afterAdvisoryCleared = await saveButton.boundingBox();
  if (afterAdvisoryCleared === null) {
    throw new Error('the Save button should still have a bounding box after the advisory clears');
  }
  expect(afterAdvisoryCleared.y).toBe(before.y);

  await page.getByRole('button', { name: /^cancel$/i }).click();
});

// Spec 305 (#2350) T013 — the one thing a dialog could never be asked to
// prove: the editor survives a reload. `OverlayEditorDialog`'s state lived
// entirely in React, so reloading the browser always landed back on the
// bare `/overlays` list with the draft's edits gone; this is exactly the
// defect a route fixes (spec.md "The edit page survives a reload").
test('the edit page survives a reload (spec 305, #2350)', async ({ page }) => {
  test.setTimeout(FIRST_WRITE_TEST_TIMEOUT_MS);

  await signInAsOperator(page);

  await openSection(page, 'Overlays');

  const name = `E2E Reload ${Date.now()}`;
  await createOverlayDraft(page, name);

  const row = page.getByRole('listitem').filter({ hasText: name });
  await row.getByRole('button', { name: /^edit draft$/i }).click();
  await expect(page).toHaveURL(/\/overlays\/[^/]+\/revisions\/1\/edit$/);
  const urlBeforeReload = page.url();

  const textField = page.getByTestId('overlay-editor-text');
  // DEFAULT_INPUT's own label text (OverlayDraftForm.tsx) — this draft was
  // never edited, so the stored value is whatever the create page seeded.
  await expect(textField).toHaveValue('Overlay text');

  const canvas = page.getByTestId('overlay-editor-canvas');
  const label = page.getByTestId('overlay-editor-label');

  async function labelPositionRelativeToCanvas(): Promise<{ x: number; y: number }> {
    const canvasBox = await canvas.boundingBox();
    const labelBox = await label.boundingBox();
    if (canvasBox === null || labelBox === null) {
      throw new Error('the canvas and the label should both have a bounding box once the edit page has rendered');
    }
    return {
      x: (labelBox.x - canvasBox.x) / canvasBox.width,
      y: (labelBox.y - canvasBox.y) / canvasBox.height,
    };
  }

  // Phase-6 review (should-fix 2): the draft was never moved off
  // `createOverlayDraft`'s default geometry, and the page's own loading
  // placeholder (`OverlayEditPage.tsx`'s `PLACEHOLDER_ELEMENTS`) normalizes
  // to that SAME default — so comparing default-against-default here could
  // not have told "reload preserved the saved position" from "reload
  // preserved nothing at all, and both reads happened to land on the
  // default". Dragging the label and saving before the reload, per spec.md
  // step 4 ("the label is where you left it"), is what makes the two
  // distinguishable.
  const defaultPosition = await labelPositionRelativeToCanvas();

  const box = await label.boundingBox();
  if (box === null) {
    throw new Error('the overlay label should have a bounding box once the edit page has rendered');
  }
  await page.mouse.move(box.x + box.width / 2, box.y + box.height / 2);
  await page.mouse.down();
  await page.mouse.move(box.x + box.width / 2 + 150, box.y + box.height / 2 + 60, { steps: 10 });
  await page.mouse.up();

  const movedPosition = await labelPositionRelativeToCanvas();
  // The drag actually moved it off the default — otherwise the rest of this
  // test would still be comparing default against default.
  expect(Math.abs(movedPosition.x - defaultPosition.x)).toBeGreaterThan(0.02);

  const saveDraftButton = page.getByRole('button', { name: /^save draft$/i });
  await expect(saveDraftButton).toHaveAttribute('aria-disabled', 'false');
  await saveDraftButton.click();
  await expect(page).toHaveURL(/\/overlays$/, { timeout: FIRST_WRITE_TIMEOUT_MS });

  // Re-open the same draft so the moved, saved geometry — not the create
  // page's default — is what is on screen when the reload below happens.
  await row.getByRole('button', { name: /^edit draft$/i }).click();
  await expect(page).toHaveURL(urlBeforeReload);

  const beforeReload = await labelPositionRelativeToCanvas();
  expect(beforeReload.x).toBeCloseTo(movedPosition.x, 2);

  await page.reload();

  // The URL survives the reload unchanged — the point of the route, where
  // the dialog had nothing to survive it with at all.
  expect(page.url()).toBe(urlBeforeReload);
  await expect(textField).toHaveValue('Overlay text');

  const afterReload = await labelPositionRelativeToCanvas();
  // Normalised to the canvas, not raw pixels (plan.md's own reasoning for
  // every normalized-coordinate assertion in this suite): the canvas may
  // measure a handful of pixels differently across a reload (a scrollbar
  // appearing, a font metric settling) without the label's actual, stored
  // position having moved at all.
  expect(afterReload.x).toBeCloseTo(beforeReload.x, 2);
  expect(afterReload.y).toBeCloseTo(beforeReload.y, 2);
});

// Spec 305 (#2350) T013 — FR-006, the whole point of moving off the dialog:
// the canvas is no longer capped at the dialog's 800px-in-a-448px-box
// overflow. 1920x1080 is also kiosk-label-scales-with-its-tile.spec.ts's
// viewport, chosen for the same reason — a size the old modal could never
// have grown into regardless of the browser window around it.
test.describe('at a 1920x1080 viewport', () => {
  test.use({ viewport: { width: 1920, height: 1080 } });

  test('the canvas is wider than 800px and stays 16:9 (spec 305, #2350)', async ({ page }) => {
    await signInAsOperator(page);

    await openSection(page, 'Overlays');

    await page.getByRole('button', { name: /new overlay/i }).click();
    await expect(page).toHaveURL(/\/overlays\/new$/);

    const canvas = page.getByTestId('overlay-editor-canvas');

    // Phase-6 review (should-fix 3): `ResizeObserver` delivers after
    // layout, so a bounding-box read taken immediately after the URL check
    // above can still observe the 800px default — poll until the fit has
    // actually landed, then take the one measurement the aspect-ratio
    // assertion below needs.
    await expect.poll(async () => (await canvas.boundingBox())?.width).toBeGreaterThan(800);

    const box = await canvas.boundingBox();
    if (box === null) {
      throw new Error('the canvas should have a bounding box once the create page has rendered');
    }
    const expectedHeight = (box.width * 9) / 16;
    expect(Math.abs(box.height - expectedHeight)).toBeLessThanOrEqual(1);
  });
});
