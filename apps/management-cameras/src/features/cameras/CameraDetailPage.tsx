import { camerasApi, useGetCameraQuery } from '@smart-sentinel-eye/shared/api/cameras.api';
import { Badge } from '@smart-sentinel-eye/shared/ui/composites/Badge';
import { RetryBanner } from '@smart-sentinel-eye/shared/ui/composites/RetryBanner';
import { useAssignedFabs, useLatestAccessToken, useRevocationFallback } from '@smart-sentinel-eye/shared/hooks';
import { type ComponentRef, useEffect, useRef, useState, type ReactNode } from 'react';
import type { SerializedError } from '@reduxjs/toolkit';
import type { FetchBaseQueryError } from '@reduxjs/toolkit/query';
import { useAuth } from 'react-oidc-context';
import { Link, useParams } from 'react-router-dom';
import { Button } from '@smart-sentinel-eye/shared/ui/primitives/Button';
import { CameraDetailViewer } from './CameraDetailViewer';
import { EditCameraAddressDialog } from './EditCameraAddressDialog';
import { RenameCameraDialog } from './RenameCameraDialog';
import { RetireCameraDialog } from './RetireCameraDialog';

const RETIRED = 'Decommissioned';

/**
 * One camera (spec 030 FR-001). The endpoint has existed since spec 029 and
 * nothing called it until now.
 */
export function CameraDetailPage() {
  const headingRef = useRef<ComponentRef<'h1'>>(null);
  const { cameraIdentifier = '' } = useParams();
  const auth = useAuth();
  const fabs = useAssignedFabs();
  // `CameraViewer` puts this into the dependency array of its decode sampler, so
  // the identity matters here (issue 1889); the hook says why. `useWhepSession`
  // guards its own use of the prop behind a ref, so the peer connection survives
  // an unstable getter — the sampler is what does not.
  const getToken = useLatestAccessToken(auth.user?.access_token);
  const [editing, setEditing] = useState(false);
  const [retiring, setRetiring] = useState(false);
  const [renaming, setRenaming] = useState(false);
  const {
    data: camera,
    currentData,
    isLoading,
    isFetching,
    error,
    refetch,
    requestId,
    // Spec 317 (#2751), D2: suspended while a dialog holds this record's
    // `version` live (`If-Match`, ADR-0113) behind a modal — a focus
    // refresh must not advance it silently under an edit the operator has
    // not seen.
  } = useGetCameraQuery({ cameraIdentifier }, { refetchOnFocus: !(editing || renaming || retiring) });

  // Spec 310 (#2725). Three consecutive 403 refreshes of this identifier take
  // the record off screen — the operator's access was revoked mid-session,
  // and the existing refresh-failure banner alone would keep it (and its
  // viewer and controls) visible indefinitely. `refused` masks `record`
  // below, so the status itself is never read here (FR-005).
  // Spec 313 (#2750): cameras are never deleted (no MapDelete, no repository
  // removal — spec 032), and `currentData` is only ever this identifier's
  // own cache entry, so a 404 while it still holds a record means the
  // operator lost the fab (spec 029 FR-006 answers fab refusals 404), not
  // that the camera stopped existing. Must be `currentData`, not `data` —
  // `data` can still carry the previous identifier's record across a
  // navigation, which would make a fresh identifier's first-load 404 a
  // strike.
  const refused = useRevocationFallback(
    cameraIdentifier,
    { error, isFetching, requestId, notFoundRevokes: currentData !== undefined },
    {
      endpoint: camerasApi.endpoints.getCamera,
      args: { cameraIdentifier },
    },
  );

  // `camera` (`data`) can still hold a *previously viewed* identifier's record
  // for a moment after the URL changes — including across a same-instance
  // navigation away and back, where RTK Query's `lastResult` fallback carries
  // it forward with no refetch in between — while `currentData` is only ever
  // the cache entry for the identifier being requested right now. `record` is
  // what both the gate below and every render site read, so neither can
  // disagree about which identifier is on screen.
  const record = refused ? undefined : error !== undefined ? currentData : camera;

  // Retiring takes Retire camera, Rename and Correct the address with it, so focus would fall to <body>.
  // Only a retirement this page confirmed owes the move: another operator's takes nothing from this one.
  const retiredNow = record?.status === RETIRED;
  const owed = useRef(false);
  useEffect(() => {
    owed.current = false;
  }, [cameraIdentifier]);
  useEffect(() => {
    if (!owed.current || !retiredNow) return;
    const active = document.activeElement;
    // The confirmation is still open, so the refetch beat its closing: wait for the next render.
    if (active?.closest('[role="alertdialog"][data-state="open"]')) return;
    owed.current = false;
    // A confirmation that is still closing holds focus, and on unmount returns it to a button that is already gone.
    if (active === null || active === document.body || active.closest('[role="alertdialog"]') !== null) {
      headingRef.current?.focus();
    }
  });

  // `data` may still be the previous identifier's record (see above); while
  // this identifier's first response is in flight and nothing has failed,
  // show loading. A background refetch keeps `currentData`, and a refusal
  // keeps `error`, so neither reaches this branch.
  if (isLoading || (isFetching && currentData === undefined && error === undefined)) {
    return <Surface>Loading…</Surface>;
  }

  if (record === undefined && !refused && isServerUnreached(error)) {
    return (
      <Surface>
        <h1 className="mb-6 text-2xl font-semibold">Camera</h1>
        <RetryBanner message="Could not load this camera." retrying={isFetching} onRetry={() => refetch()} />
      </Surface>
    );
  }

  // FR-008. Every refusal renders the same sentence, and that is the whole
  // requirement rather than an omission.
  //
  // The API answers a camera in another fab exactly as it answers one that was
  // never registered, because a camera record carries its RTSP address and a
  // distinguishable refusal lets an operator enumerate another plant's hardware
  // one request at a time. The app can undo that in a single helpful sentence —
  // "you do not have access to this camera" — which is why there is nothing to
  // branch on here and no error code is inspected.
  //
  // The second clause guards a navigation, not a refresh: `record` resolves to
  // `currentData` whenever `error` is set, and `currentData` is only ever the
  // cache entry for the identifier being requested right now. Refusing whenever
  // a failed request has no record for the current identifier — rather than
  // whenever it merely has no record at all — is what keeps a refused camera in
  // another fab (or a stale record carried over from one) from rendering as the
  // last camera the operator happened to be looking at.
  if (record === undefined) {
    return (
      <Surface>
        <h1 className="text-2xl font-semibold">No such camera</h1>
        <p className="text-fg-muted">
          Nothing here matches that identifier. <Link to="/cameras">Back to cameras</Link>
        </p>
      </Surface>
    );
  }

  const retired = record.status === RETIRED;
  // The server infers a single fab and refuses to guess between two.
  const fabId = fabs.length > 1 ? record.fab : undefined;

  return (
    <Surface>
      <header className="mb-6 flex items-center justify-between">
        <div className="flex items-center gap-3">
          <h1 ref={headingRef} tabIndex={-1} className="text-2xl font-semibold focus:outline-none">
            {record.name}
          </h1>
          {retired ? <Badge tone="neutral">Retired</Badge> : null}
        </div>
        <div className="flex items-center gap-4">
          {/* Spec 035 FR-009, gated like the two beside it. Ordered first
              because it corrects the thing the heading shows; the destructive
              control stays last, before the link. A fourth control here wants a
              menu rather than a fourth button. */}
          {retired ? null : (
            <Button variant="secondary" onClick={() => setRenaming(true)}>
              Rename
            </Button>
          )}
          {/* FR-007: absent for a retired camera, not present-and-failing. The
              refusal has to be visible before the attempt — discovering it on
              submit is the thing the requirement rules out. */}
          {retired ? null : <Button onClick={() => setEditing(true)}>Correct the address</Button>}
          {/* Spec 032 FR-004, gated the same way and for the same reason. A
              retired camera cannot be retired again in any sense the operator
              cares about, and offering the control would imply otherwise. */}
          {retired ? null : (
            <Button variant="danger" onClick={() => setRetiring(true)}>
              Retire camera
            </Button>
          )}
          <Link to="/cameras" className="text-sm text-fg-muted hover:text-fg-primary">
            Back to cameras
          </Link>
        </div>
      </header>

      <RetryBanner
        failed={error !== undefined}
        retrying={isFetching}
        onRecovered={() => headingRef.current?.focus()}
        message="Could not refresh this camera — what you see may be out of date."
        onRetry={() => refetch()}
      />

      {/* FR-001/FR-002: the picture is part of the page, not something opened
          and dismissed. CameraViewer already carries `relative aspect-video
          w-full`, so the page supplies a maximum width and nothing else — an
          aspect or height constraint here would fight it.

          FR-004: absent for a retired camera, gated like every other control
          above. Retirement stops the stream deliberately, so a viewer reporting
          "Stream is offline" would describe an intended outcome as a fault; the
          notice below says so in words instead. */}
      {retired ? null : (
        <div className="mb-6 max-w-3xl">
          <CameraDetailViewer cameraIdentifier={record.cameraIdentifier} getToken={getToken} cameraName={record.name} />
        </div>
      )}

      <EditCameraAddressDialog
        open={editing}
        onOpenChange={setEditing}
        cameraIdentifier={record.cameraIdentifier}
        fabId={fabId}
        focusFallback={() => headingRef.current?.focus()}
      />

      <RenameCameraDialog
        open={renaming}
        onOpenChange={setRenaming}
        cameraIdentifier={record.cameraIdentifier}
        version={record.version}
        currentName={record.name}
        fabId={fabId}
        focusFallback={() => headingRef.current?.focus()}
      />

      <RetireCameraDialog
        open={retiring}
        onOpenChange={setRetiring}
        cameraIdentifier={record.cameraIdentifier}
        name={record.name}
        fabId={fabId}
        onRetired={() => {
          owed.current = true;
        }}
      />

      {/* FR-007. A retired camera opens and says so — the record outlives the
          hardware, and the audit trail refers to it. What it must not do is
          offer an edit control that fails on submit, which is why the refusal
          is stated here rather than discovered later. */}
      {retired ? (
        <p role="status" className="mb-6 rounded-md border border-fg-muted/30 px-3 py-2 text-sm text-fg-muted">
          This camera is retired. Its record is kept, but it can no longer be changed, and its live stream has stopped —
          there is no picture to show.
        </p>
      ) : null}

      <dl className="grid grid-cols-[10rem_1fr] gap-y-3 text-sm">
        <Field label="Fab">{record.fab}</Field>
        <Field label="RTSP URL">
          <code className="text-xs text-fg-muted">{record.rtspUrl}</code>
        </Field>
        <Field label="Registered">{new Date(record.registeredAt).toLocaleString()}</Field>
        <Field label="Status">{record.status}</Field>
      </dl>
    </Surface>
  );
}

/** No answer about the camera: the request never arrived, or the server failed. */
function isServerUnreached(error: FetchBaseQueryError | SerializedError | undefined): boolean {
  if (error === undefined || !('status' in error)) return false;
  if (error.status === 'FETCH_ERROR' || error.status === 'TIMEOUT_ERROR') return true;
  const status = error.status === 'PARSING_ERROR' ? error.originalStatus : error.status;
  return typeof status === 'number' && status >= 500;
}

function Field({ label, children }: { label: string; children: ReactNode }) {
  return (
    <>
      <dt className="text-fg-muted">{label}</dt>
      <dd>{children}</dd>
    </>
  );
}

function Surface({ children }: { children: ReactNode }) {
  return <section className="p-6">{children}</section>;
}
