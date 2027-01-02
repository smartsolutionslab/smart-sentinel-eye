import { describe, it, expect, vi, beforeEach } from 'vitest';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { Provider } from 'react-redux';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { createApiStore } from '@smart-sentinel-eye/shared/store';

const listCameras = vi.hoisted(() => vi.fn());

// `currentData` and `refetch` are optional here — spec 211's tests set them
// explicitly per case (US1-A/B/C/G); every pre-existing mockReturnValue omits
// both, unedited, and stays valid because neither is required. `isFetching` is
// optional for the same reason (spec 256, issue #2522): every pre-existing
// mockReturnValue omits it, which is falsy and renders as it always has (the
// unreachable-in-real-RTK row 7 of the plan's table) — only the new tests
// below set it.
type GetCameraResult = {
  data: unknown;
  currentData?: unknown;
  isLoading: boolean;
  isFetching?: boolean;
  error: unknown;
  refetch?: unknown;
  // Spec 310 (#2725) T003. Optional, like `isFetching` above and for the same
  // reason: every pre-existing mockReturnValue omits it, which is `undefined`
  // and must never count a strike (plan.md §1.2) — only the new tests below
  // set it.
  requestId?: string;
};

const getCamera = vi.hoisted(() =>
  vi.fn<() => GetCameraResult>(() => ({ data: undefined, isLoading: false, error: undefined })),
);

vi.mock('@smart-sentinel-eye/shared/api/cameras.api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@smart-sentinel-eye/shared/api/cameras.api')>();
  return {
    ...actual,
    useGetCameraQuery: (...args: unknown[]) => getCamera(...(args as [])),
    // Not stubbed with data on purpose: T025 asserts this is never called, so a
    // detail view that reached for the catalogue would fail rather than quietly
    // work off a cached list.
    useListCamerasQuery: (...args: unknown[]) => {
      listCameras(...(args as []));
      return { data: undefined, isLoading: false, isFetching: false, error: undefined, refetch: vi.fn() };
    },
  };
});

const ACCESS_TOKEN = 'operator-access-token';
const RENEWED_TOKEN = 'operator-access-token-after-silent-renew';

// Mutable so a test can move the token the way a silent renew does, and see
// whether the getter follows it without changing identity.
const currentToken = { value: ACCESS_TOKEN };

vi.mock('react-oidc-context', () => ({
  useAuth: () => ({ user: { access_token: currentToken.value, scope: 'sse.cameras.write' } }),
}));

// Every render of the viewer, in order, with the props it was handed. An array
// rather than a single capture because T009 compares `getToken` across two
// renders — a stability check needs both, and keeping only the latest would
// pass against a getter rebuilt on every render.
const viewerRenders = vi.hoisted(
  () =>
    [] as {
      cameraIdentifier: string;
      getToken: () => Promise<string | null>;
      cameraName?: string;
    }[],
);

// CameraViewer mounts a WhepClient that talks to RTCPeerConnection, and jsdom
// has no such global — so the composite is stubbed rather than simulated. This
// is the same reason CameraViewerPanel.test.tsx stubbed it, carried across when
// that file was deleted.
//
// It is also the honest limit of this file: nothing below proves a picture
// appears. What it proves is that the page *reaches* the viewer and hands it a
// credential the operator actually holds.
vi.mock('@smart-sentinel-eye/shared/ui/composites/CameraViewer', () => ({
  CameraViewer: (props: { cameraIdentifier: string; getToken: () => Promise<string | null>; cameraName?: string }) => {
    viewerRenders.push(props);
    return <div data-testid="camera-viewer">viewer:{props.cameraIdentifier}</div>;
  },
}));

const { CameraDetailPage } = await import('./CameraDetailPage');
const { camerasApi } = await import('@smart-sentinel-eye/shared/api/cameras.api');
const { streamsApi } = await import('@smart-sentinel-eye/shared/api/streams.api');
// Spec 316 T009: see CamerasPage.test.tsx's own comment.
const store = createApiStore([camerasApi, streamsApi]);

const camera = {
  cameraIdentifier: '11111111-1111-1111-1111-111111111111',
  version: 7,
  fab: 'munich',
  name: 'Line-1-Entrance',
  rtspUrl: 'rtsp://10.0.5.12/h264',
  registeredAt: '2026-05-24T10:00:00Z',
  status: 'Registered',
};

// A second, fully distinct record — used only by the render-site regression
// test below, where `data` and `currentData` must disagree about *which*
// camera to show, not merely about whether one is present.
const otherCamera = {
  cameraIdentifier: '44444444-4444-4444-4444-444444444444',
  version: 3,
  fab: 'dresden',
  name: 'Line-2-Loading-Dock',
  rtspUrl: 'rtsp://10.0.7.4/h264',
  registeredAt: '2026-06-01T09:00:00Z',
  status: 'Registered',
};

function renderAt(identifier: string) {
  return render(
    <Provider store={store}>
      <MemoryRouter initialEntries={[`/cameras/${identifier}`]}>
        <Routes>
          <Route path="/cameras/:cameraIdentifier" element={<CameraDetailPage />} />
        </Routes>
      </MemoryRouter>
    </Provider>,
  );
}

describe('CameraDetailPage', () => {
  beforeEach(() => {
    listCameras.mockClear();
    viewerRenders.length = 0;
    currentToken.value = ACCESS_TOKEN;
    getCamera.mockReturnValue({ data: camera, isLoading: false, error: undefined });
  });

  it('Shows the camera it was asked for', () => {
    renderAt(camera.cameraIdentifier);

    expect(screen.getByRole('heading', { name: 'Line-1-Entrance' })).toBeInTheDocument();
    expect(screen.getByText('munich')).toBeInTheDocument();
    expect(screen.getByText('rtsp://10.0.5.12/h264')).toBeInTheDocument();

    // The counterpart to the retired case below: an active camera offers the
    // correction, so the absence there is scoping rather than the control
    // simply never having been built.
    expect(screen.getByRole('button', { name: /correct the address/i })).toBeInTheDocument();
  });

  /**
   * FR-003 and SC-002. A detail view that rendered correctly while fetching the
   * whole catalogue would pass every other test in this file — the saving is
   * invisible from the outside, so it has to be asserted directly.
   */
  it('Does not fetch the catalogue to show one camera', () => {
    renderAt(camera.cameraIdentifier);

    expect(listCameras).not.toHaveBeenCalled();
  });

  /**
   * FR-007. Retirement takes a camera out of the default listing, not out of
   * existence — the record is what the audit trail refers to.
   */
  it('Opens a retired camera and says it is retired', () => {
    getCamera.mockReturnValue({
      data: { ...camera, status: 'Decommissioned' },
      isLoading: false,
      error: undefined,
    });

    renderAt(camera.cameraIdentifier);

    expect(screen.getByRole('heading', { name: 'Line-1-Entrance' })).toBeInTheDocument();

    // The explanation, not just the badge — an operator has to know the record
    // is kept and that the camera cannot be changed, which is what stops the
    // absence of an edit control reading as a bug.
    expect(screen.getByRole('status')).toHaveTextContent(/retired/i);
    expect(screen.getByRole('status')).toHaveTextContent(/no longer be changed/i);

    // T031. Absent, not present-and-failing. Asserting that submitting fails
    // would pass against a dialog the operator can open and fill in before
    // being refused, which is exactly what FR-007 rules out.
    expect(screen.queryByRole('button', { name: /correct the address/i })).toBeNull();
  });

  /**
   * Spec 297 (issue #2635) T004. Characterisation, observed green on the
   * untouched tree (`ab030e5a`) before any source edit — no case named
   * "Retired" existed before this one (spec §1). Pins that the "Retired"
   * marker shows iff the camera is retired, independent of its markup. Must
   * pass unmodified after the conversion to a Badge (ADR-0139/0144 §6).
   */
  it('Shows "Retired" beside the name iff the camera is retired', () => {
    renderAt(camera.cameraIdentifier);
    expect(screen.queryByText('Retired')).not.toBeInTheDocument();
  });

  it('Shows "Retired" beside the name for a retired camera', () => {
    getCamera.mockReturnValue({ data: { ...camera, status: 'Decommissioned' }, isLoading: false, error: undefined });
    renderAt(camera.cameraIdentifier);
    expect(screen.getByText('Retired')).toBeInTheDocument();
  });

  /**
   * Spec 297 (issue #2635) T011, US3, FR-007. RED: today's "Retired" marker
   * (`CameraDetailPage.tsx:98`) is `bg-fg-muted/15 px-2 py-1` — a call-site
   * alpha modifier, not the shared Badge's neutral tone. After the
   * conversion it is a neutral Badge (`bg-bg-raised`, no alpha modifier).
   */
  it('Shows "Retired" as a neutral Badge, with no alpha modifier', () => {
    getCamera.mockReturnValue({ data: { ...camera, status: 'Decommissioned' }, isLoading: false, error: undefined });
    renderAt(camera.cameraIdentifier);

    const retired = screen.getByText('Retired');
    expect(retired.className).toContain('bg-bg-raised');
    const offending = retired.className.split(/\s+/).filter((token) => /\/\d+$/.test(token));
    expect(offending).toEqual([]);
  });

  /**
   * Spec 032 T013 / FR-004. The same shape as the assertion above, for the
   * same reason: a disabled control still tells the operator the action is
   * conceptually available, and for a terminal state that is untrue.
   */
  it('Offers no way to retire a camera that is already retired', () => {
    getCamera.mockReturnValue({
      data: { ...camera, status: 'Decommissioned' },
      isLoading: false,
      error: undefined,
    });

    renderAt(camera.cameraIdentifier);

    expect(screen.queryByRole('button', { name: /retire camera/i })).toBeNull();
  });

  /**
   * The counterpart, without which the assertion above passes against a page
   * that renders no controls at all — including on an active camera, where the
   * whole feature would then be missing and every test still green.
   */
  it('Offers to retire an active camera', () => {
    renderAt(camera.cameraIdentifier);

    expect(screen.getByRole('button', { name: /retire camera/i })).toBeInTheDocument();
  });

  /**
   * Spec 035 T014 / FR-009. A third control, gated the same way and asserted
   * the same way — absent, not disabled. A disabled control says the action is
   * conceptually available, and for a terminal state that is untrue.
   */
  it('Offers no way to rename a camera that is already retired', () => {
    getCamera.mockReturnValue({
      data: { ...camera, status: 'Decommissioned' },
      isLoading: false,
      error: undefined,
    });

    renderAt(camera.cameraIdentifier);

    expect(screen.queryByRole('button', { name: /^rename$/i })).toBeNull();
  });

  /** The counterpart, so the absence above cannot pass vacuously. */
  it('Offers to rename an active camera', () => {
    renderAt(camera.cameraIdentifier);

    expect(screen.getByRole('button', { name: /^rename$/i })).toBeInTheDocument();
  });

  /**
   * FR-001 / FR-006 — asserted **from the page**, which is the whole point.
   *
   * `CameraViewerPanel` had three green tests describing a viewer no operator
   * could reach, because they rendered the component directly. That state was
   * indistinguishable from a working one for four specs. Rendering the composite
   * in isolation does not count as reaching it; opening the camera's page does.
   */
  it('Shows the camera it was asked for, live', () => {
    renderAt(camera.cameraIdentifier);

    expect(screen.getByTestId('camera-viewer').textContent).toContain(camera.cameraIdentifier);
  });

  /**
   * Spec 228 FR-007 (item 3). The video needs an accessible name, and the page
   * is the only place that knows the camera's name — `CameraViewer` itself
   * holds only the identifier. Asserted from the page, the same way as the
   * getToken test above: a prop that reaches the mock is a prop that would
   * reach the real composite.
   */
  it('Names the viewer with the camera it is showing', () => {
    renderAt(camera.cameraIdentifier);

    expect(viewerRenders.at(-1)!.cameraName).toBe(camera.name);
  });

  /**
   * FR-003 / FR-007, and the assertion the previous code failed.
   *
   * The deleted placeholder read `sessionStorage.getItem('keycloak:access_token')`
   * — a key nothing in the product writes — so it rendered perfectly and resolved
   * to `null`. A viewer holding a credential nobody issued fails exactly like no
   * viewer at all, and passes any check that asks only whether something rendered.
   *
   * The second half guards issue 1889: a `getToken` rebuilt on every render
   * clears `CameraViewer`'s decode sampler before it takes a second sample, so
   * the leg reports none. Nothing visible fails.
   *
   * The token is moved the way a silent renew moves it, because a re-render
   * alone is too weak a test. Opening a dialog only changes local state, so
   * `useCallback(…, [auth.user?.access_token])` would hold its identity across
   * one and pass — while restarting the sampler on every renew in production.
   * Changing the token separates empty deps from that, and asserts the ref
   * still carries the new value: stability must not cost freshness.
   */
  it('Hands the viewer the operator token, from a getter that survives a silent renew', async () => {
    const user = userEvent.setup();
    renderAt(camera.cameraIdentifier);

    const first = viewerRenders.at(0);
    expect(first).toBeDefined();
    await expect(first!.getToken()).resolves.toBe(ACCESS_TOKEN);

    // A plain re-render first — the weaker half, which catches an inline arrow.
    await user.click(screen.getByRole('button', { name: /^rename$/i }));
    expect(viewerRenders.length).toBeGreaterThan(1);
    expect(viewerRenders.at(-1)!.getToken).toBe(first!.getToken);

    // Then the renew. Same function, new token.
    currentToken.value = RENEWED_TOKEN;
    await user.click(screen.getByRole('button', { name: /^cancel$/i }));

    expect(viewerRenders.at(-1)!.getToken).toBe(first!.getToken);
    await expect(first!.getToken()).resolves.toBe(RENEWED_TOKEN);
  });

  /**
   * FR-004, both halves in one test because one without the other is the
   * ambiguity the requirement removes.
   *
   * Retirement stops the stream deliberately. A page that simply omitted the
   * viewer would leave a reader free to conclude the video is broken — and a
   * viewer left mounted would report "Stream is offline", describing an intended
   * outcome as a fault.
   */
  it('Shows a retired camera no viewer, and says the stream is why', () => {
    getCamera.mockReturnValue({
      data: { ...camera, status: 'Decommissioned' },
      isLoading: false,
      error: undefined,
    });

    renderAt(camera.cameraIdentifier);

    expect(screen.queryByTestId('camera-viewer')).toBeNull();
    expect(screen.getByRole('status')).toHaveTextContent(/stream/i);
  });

  /**
   * Spec 032 T014 / FR-012 — asserted as an **absence**, which is why it needs
   * this explanation to survive review.
   *
   * Retirement is idempotent: the endpoint answers `204` whether or not this
   * operator caused it. So the app cannot distinguish "I retired it" from "it
   * was already retired", and must not narrate one. Open the same camera in
   * two tabs and retire in both — both succeed, and a page announcing "Camera
   * retired" has told one of them something false.
   *
   * <p>
   * The retired notice already on the page is fine and is asserted above: "This
   * camera **is** retired" describes a state. What is forbidden is reporting an
   * **event** — a claim about what just happened and who caused it. There is no
   * toast infrastructure in this app and none is added; the page state is the
   * feedback.
   * </p>
   */
  it('Never claims this operator retired the camera', () => {
    getCamera.mockReturnValue({
      data: { ...camera, status: 'Decommissioned' },
      isLoading: false,
      error: undefined,
    });

    const { container } = renderAt(camera.cameraIdentifier);

    expect(container.textContent).not.toMatch(/camera retired/i);
    expect(container.textContent).not.toMatch(/you retired/i);
    expect(container.textContent).not.toMatch(/has been retired/i);
    expect(container.textContent).not.toMatch(/successfully/i);
  });

  /**
   * FR-008, and the reason this file asserts sameness rather than a message.
   *
   * The API answers a camera in another fab exactly as it answers one that
   * never existed, because a camera record carries its RTSP address. The app
   * can undo that in one helpful sentence, so what is checked is that both
   * causes render the *same* thing — not that each renders something.
   */
  it('Reports a camera it may not see exactly as one that does not exist', () => {
    getCamera.mockReturnValue({ data: undefined, isLoading: false, error: { status: 404 } });
    const { container: refusedForAnotherFab } = renderAt('22222222-2222-2222-2222-222222222222');
    const crossFab = refusedForAnotherFab.innerHTML;

    getCamera.mockReturnValue({ data: undefined, isLoading: false, error: { status: 404 } });
    const { container: refusedForUnknown } = renderAt('33333333-3333-3333-3333-333333333333');

    expect(refusedForUnknown.innerHTML).toBe(crossFab);
    expect(screen.getAllByRole('heading', { name: /no such camera/i }).length).toBeGreaterThan(0);

    // Spec 032 T015. Re-checked because this feature added a control that could
    // appear for one cause and not the other: "no retire button, because this
    // isn't yours" and "no retire button, because there is no camera" have to
    // be the same page. The innerHTML comparison above already covers it, but
    // only implicitly — and an implicit guarantee is one a later refactor can
    // drop without any test naming what was lost.
    expect(screen.queryByRole('button', { name: /retire camera/i })).toBeNull();

    // Spec 035 T015. The third control, named for the same reason. Each feature
    // that adds one adds a way for the two causes to look different, so each
    // names its own rather than trusting the comparison above to have covered
    // something nobody wrote down.
    expect(screen.queryByRole('button', { name: /^rename$/i })).toBeNull();
  });

  it('Says nothing about access, ever', () => {
    getCamera.mockReturnValue({ data: undefined, isLoading: false, error: { status: 404 } });

    const { container } = renderAt('22222222-2222-2222-2222-222222222222');

    // The specific sentence that would undo spec 029's indistinguishability at
    // the last hop, and the one most likely to be added later as an
    // improvement.
    expect(container.textContent).not.toMatch(/access|permission|not yours|another fab/i);
  });

  /**
   * US1-A (issue #2432 / spec 211) — the filed defect, and the happy path of
   * the fix. A refetch of *this* identifier fails, but the record in hand is
   * still this identifier's own (`currentData` is set) — so the page must
   * keep showing it rather than replacing it with "No such camera".
   *
   * Deliberately adjacent to the "conflict case" test right after it: a
   * `data`-gated implementation (the bug this spec fixes) passes this test
   * and fails that one, so neither is redundant with the other even though
   * both set `data` to a camera. Do not delete either as a duplicate of the
   * other — a `data`-only gate would wrongly pass the pair.
   */
  it('Keeps showing the camera when its own refresh fails', () => {
    const refetch = vi.fn();
    getCamera.mockReturnValue({
      data: camera,
      currentData: camera,
      isLoading: false,
      error: { status: 503 },
      refetch,
    });

    renderAt(camera.cameraIdentifier);

    expect(screen.getByRole('heading', { name: 'Line-1-Entrance' })).toBeInTheDocument();
    expect(screen.getByText('munich')).toBeInTheDocument();
    expect(screen.getByText('rtsp://10.0.5.12/h264')).toBeInTheDocument();
    expect(screen.getByText('Status').nextElementSibling).toHaveTextContent('Registered');

    expect(screen.getByRole('alert')).toHaveTextContent(/could not refresh/i);
    expect(screen.getByRole('button', { name: /retry/i })).toBeInTheDocument();

    expect(screen.queryByRole('heading', { name: /no such camera/i })).toBeNull();
  });

  /**
   * US1-C — the pairing spec 211 calls load-bearing, kept next to US1-A on
   * purpose (see the comment there). The operator has navigated to an
   * identifier the API refuses outright: no record for *this* identifier
   * (`currentData` is undefined), even though `data` still holds a
   * previously-viewed camera's record (RTK Query can carry `data` over across
   * an argument change). A gate that read `data` instead of `currentData`
   * would pass US1-A and wrongly render the stale record here too — this is
   * the test that catches that, so it must not be deleted as "the same case".
   */
  it('Shows no such camera when the failed identifier has no record of its own', () => {
    const refetch = vi.fn();
    getCamera.mockReturnValue({
      data: camera,
      currentData: undefined,
      isLoading: false,
      error: { status: 404 },
      refetch,
    });

    renderAt('22222222-2222-2222-2222-222222222222');

    expect(screen.getByRole('heading', { name: /no such camera/i })).toBeInTheDocument();
    expect(screen.queryByText(camera.name)).toBeNull();
    expect(screen.queryByText(camera.rtspUrl)).toBeNull();
    expect(screen.queryByRole('button', { name: /retry/i })).toBeNull();
    expect(screen.queryByRole('alert')).toBeNull();
  });

  /**
   * The render-site counterpart to US1-C above. That test catches a
   * `data`-sourced *gate*: it fixes `data` on some other camera's record
   * while `currentData` is undefined, and the page must refuse rather than
   * render `data`. This test catches the render sites themselves still
   * reading `data` after the gate was already fixed to read `currentData` —
   * the gate passes (because `currentData` is defined, just for a *different*
   * camera than `data`), but a `data`-sourced heading, address, or dialog
   * prop would show the wrong camera's record at this identifier's URL.
   */
  it('Shows the current identifier record, not a stale one carried over in data', () => {
    const refetch = vi.fn();
    getCamera.mockReturnValue({
      data: camera,
      currentData: otherCamera,
      isLoading: false,
      error: { status: 503 },
      refetch,
    });

    renderAt(otherCamera.cameraIdentifier);

    expect(screen.getByRole('heading', { name: otherCamera.name })).toBeInTheDocument();
    expect(screen.getByText(otherCamera.fab)).toBeInTheDocument();
    expect(screen.getByText(otherCamera.rtspUrl)).toBeInTheDocument();

    expect(screen.getByRole('alert')).toHaveTextContent(/could not refresh/i);

    expect(screen.queryByText(camera.name)).toBeNull();
    expect(screen.queryByText(camera.rtspUrl)).toBeNull();
  });

  /** US1-B. Pressing the alert's Retry (from the US1-A state) refetches. */
  it('Retries the refresh when the operator presses Retry', async () => {
    const user = userEvent.setup();
    const refetch = vi.fn();
    getCamera.mockReturnValue({
      data: camera,
      currentData: camera,
      isLoading: false,
      error: { status: 503 },
      refetch,
    });

    renderAt(camera.cameraIdentifier);

    await user.click(screen.getByRole('button', { name: /retry/i }));

    expect(refetch).toHaveBeenCalledTimes(1);
  });

  /**
   * US1-E. The alert's wording is new surface (spec 211 assumption A1), so
   * the "Says nothing about access, ever" test above — which only covers the
   * "No such camera" branch — does not reach it. Re-checked here for the
   * branch that now renders a banner alongside a record.
   */
  it('Says nothing about access while showing a refresh failure', () => {
    const refetch = vi.fn();
    getCamera.mockReturnValue({
      data: camera,
      currentData: camera,
      isLoading: false,
      error: { status: 503 },
      refetch,
    });

    const { container } = renderAt(camera.cameraIdentifier);

    expect(container.textContent).not.toMatch(/access|permission|not yours|another fab/i);
  });

  /** US1-F. The ordinary path — a refresh that succeeds — is untouched. */
  it('Shows no alert when a refresh succeeds', () => {
    const refetch = vi.fn();
    getCamera.mockReturnValue({
      data: camera,
      currentData: camera,
      isLoading: false,
      error: undefined,
      refetch,
    });

    renderAt(camera.cameraIdentifier);

    expect(screen.getByRole('heading', { name: 'Line-1-Entrance' })).toBeInTheDocument();
    expect(screen.queryByRole('alert')).toBeNull();
  });

  /**
   * US1-G. A retired camera keeps its retired behaviour under a failed
   * refresh: the alert and the retired notice both show, and none of the
   * three edit controls reappear just because `error` is set.
   */
  it('Keeps the retired camera behaviour when its refresh fails', () => {
    const refetch = vi.fn();
    const retiredCamera = { ...camera, status: 'Decommissioned' };
    getCamera.mockReturnValue({
      data: retiredCamera,
      currentData: retiredCamera,
      isLoading: false,
      error: { status: 503 },
      refetch,
    });

    renderAt(camera.cameraIdentifier);

    expect(screen.getByRole('alert')).toHaveTextContent(/could not refresh/i);
    expect(screen.getByRole('status')).toHaveTextContent(/retired/i);

    expect(screen.queryByTestId('camera-viewer')).toBeNull();
    expect(screen.queryByRole('button', { name: /^rename$/i })).toBeNull();
    expect(screen.queryByRole('button', { name: /correct the address/i })).toBeNull();
    expect(screen.queryByRole('button', { name: /retire camera/i })).toBeNull();
  });

  /**
   * Spec 256 (issue #2522) — the truth table's row 8, and the fix itself.
   *
   * `isLoading` is false because `hasData` is true (RTK Query's `lastResult`
   * fallback carries `data` forward from a *previously viewed* identifier
   * across an argument change — see the comment above `record` in
   * `CameraDetailPage.tsx`). `currentData` is undefined because nothing has
   * arrived yet for THIS identifier. Today the page reads `record = camera`
   * (since `error` is undefined) and renders the previous camera's heading,
   * fab, RTSP URL and viewer under the new camera's URL. This is the case
   * `isFetching` exists to catch, and — with the pair below — is load-bearing:
   * an `isFetching`-only gate would pass this test and wrongly fail the next
   * one (row 6, a background refetch of the camera already on screen).
   */
  it('Shows loading, not the previous camera, while the new one is fetched', () => {
    getCamera.mockReturnValue({
      data: camera,
      currentData: undefined,
      isLoading: false,
      isFetching: true,
      error: undefined,
      refetch: vi.fn(),
    });

    renderAt(otherCamera.cameraIdentifier);

    expect(screen.getByText('Loading…')).toBeInTheDocument();
    expect(screen.queryByText(camera.name)).toBeNull();
    expect(screen.queryByText(camera.fab)).toBeNull();
    expect(screen.queryByText(camera.rtspUrl)).toBeNull();
    expect(screen.queryByTestId('camera-viewer')).toBeNull();
    expect(screen.queryByRole('button', { name: /^rename$/i })).toBeNull();
    expect(screen.queryByRole('button', { name: /correct the address/i })).toBeNull();
    expect(screen.queryByRole('button', { name: /retire camera/i })).toBeNull();
    expect(viewerRenders).toHaveLength(0);
  });

  /**
   * Fence for row 8 above (plan §Testing: "load-bearing, write each pair
   * adjacent"). `data` and `currentData` agree — this IS the camera on
   * screen's own record — and `isFetching` is true only because it is being
   * refreshed in the background (e.g. after a rename). A gate that reads
   * `isFetching` alone, without requiring `currentData === undefined`, would
   * flash "Loading…" on every background refetch of the camera an operator is
   * already looking at. That must not happen.
   */
  it('Keeps showing the camera while its own record is refreshed', () => {
    getCamera.mockReturnValue({
      data: camera,
      currentData: camera,
      isLoading: false,
      isFetching: true,
      error: undefined,
      refetch: vi.fn(),
    });

    renderAt(camera.cameraIdentifier);

    expect(screen.getByRole('heading', { name: 'Line-1-Entrance' })).toBeInTheDocument();
    expect(screen.queryByText('Loading…')).toBeNull();
    expect(screen.queryByRole('alert')).toBeNull();
  });

  /**
   * Fence for row 8 above, the other half of the pair (plan §Testing): a gate
   * that reads `isFetching && currentData === undefined` without also
   * requiring `error === undefined` would drop spec 211's refusal branch —
   * FR-008's "No such camera" — the moment a refused identifier's request is
   * retried while still in flight. `error` stays set the whole time a refused
   * identifier is being refetched, so this must keep reading as a refusal, not
   * flip to "Loading…".
   */
  it('Still shows no such camera while a refused identifier is refetched', () => {
    getCamera.mockReturnValue({
      data: camera,
      currentData: undefined,
      isLoading: false,
      isFetching: true,
      error: { status: 404 },
      refetch: vi.fn(),
    });

    renderAt('22222222-2222-2222-2222-222222222222');

    expect(screen.getByRole('heading', { name: /no such camera/i })).toBeInTheDocument();
    expect(screen.queryByText('Loading…')).toBeNull();
    expect(screen.queryByText(camera.name)).toBeNull();
    expect(screen.queryByRole('alert')).toBeNull();
    expect(screen.queryByRole('button', { name: /retry/i })).toBeNull();
  });
});

/**
 * Spec 310 (#2725) T003, plan.md §5 row 3. Three consecutive 403 refreshes of
 * the identifier on screen must take the record off screen, rendering the
 * page's existing no-record refusal byte-for-byte (FR-004) — not a new
 * sentence. `error !== undefined` with `currentData` set is exactly "Keeps
 * showing the camera when its own refresh fails" above (US1-A/spec 211): the
 * only thing distinguishing these cases from that one is that every response
 * here is a 403, three in a row, each carrying its own `requestId`.
 *
 * RED today: `CameraDetailPage.tsx` wires no `useRevocationFallback` call, so
 * `record` stays `currentData` regardless of how many 403s accumulate — the
 * heading stays "Line-1-Entrance" after the third one instead of flipping to
 * "No such camera".
 */
describe('CameraDetailPage — revocation fallback, three consecutive 403s (spec 310 #2725)', () => {
  beforeEach(() => {
    listCameras.mockClear();
    viewerRenders.length = 0;
    currentToken.value = ACCESS_TOKEN;
  });

  function treeFor(identifier: string) {
    return (
      <Provider store={store}>
        <MemoryRouter initialEntries={[`/cameras/${identifier}`]}>
          <Routes>
            <Route path="/cameras/:cameraIdentifier" element={<CameraDetailPage />} />
          </Routes>
        </MemoryRouter>
      </Provider>
    );
  }

  function forbiddenRefresh(requestId: string): GetCameraResult {
    return {
      data: camera,
      currentData: camera,
      isLoading: false,
      isFetching: false,
      error: { status: 403 },
      requestId,
      refetch: vi.fn(),
    };
  }

  it('Keeps the record, beside the could-not-refresh banner, after only two consecutive 403s', () => {
    getCamera.mockReturnValue(forbiddenRefresh('revocation-r1'));
    const { rerender } = render(treeFor(camera.cameraIdentifier));

    getCamera.mockReturnValue(forbiddenRefresh('revocation-r2'));
    rerender(treeFor(camera.cameraIdentifier));

    expect(screen.getByRole('heading', { name: 'Line-1-Entrance' })).toBeInTheDocument();
    expect(screen.getByRole('alert')).toHaveTextContent(/could not refresh/i);
    expect(screen.queryByRole('heading', { name: /no such camera/i })).toBeNull();
  });

  it('Shows "No such camera" — exactly as a first-load refusal does — after a third consecutive 403', () => {
    getCamera.mockReturnValue(forbiddenRefresh('revocation-r1'));
    const { rerender, container } = render(treeFor(camera.cameraIdentifier));

    getCamera.mockReturnValue(forbiddenRefresh('revocation-r2'));
    rerender(treeFor(camera.cameraIdentifier));

    getCamera.mockReturnValue(forbiddenRefresh('revocation-r3'));
    rerender(treeFor(camera.cameraIdentifier));

    expect(screen.getByRole('heading', { name: /no such camera/i })).toBeInTheDocument();
    expect(screen.queryByText(camera.name)).toBeNull();
    expect(screen.queryByText(camera.rtspUrl)).toBeNull();
    expect(screen.queryByTestId('camera-viewer')).toBeNull();
    expect(screen.queryByRole('button', { name: /^rename$/i })).toBeNull();
    expect(screen.queryByRole('button', { name: /correct the address/i })).toBeNull();
    expect(screen.queryByRole('button', { name: /retire camera/i })).toBeNull();
    expect(screen.queryByRole('alert')).toBeNull();

    // FR-004: byte-for-byte the same render as an identifier the API refuses
    // from the very first load — a different identifier so the comparison
    // cannot be satisfied by the two renders merely sharing a cache.
    getCamera.mockReturnValue({
      data: undefined,
      currentData: undefined,
      isLoading: false,
      error: { status: 404 },
    });
    const { container: firstLoadRefusal } = render(treeFor('66666666-6666-6666-6666-666666666666'));

    expect(container.innerHTML).toBe(firstLoadRefusal.innerHTML);
  });
});
