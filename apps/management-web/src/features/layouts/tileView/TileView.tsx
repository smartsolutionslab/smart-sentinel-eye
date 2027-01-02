import { skipToken } from '@reduxjs/toolkit/query';
import { useMemo, useRef, useState, type RefObject } from 'react';
import {
  useBranchDraftOverlayRevisionMutation,
  useGetOverlayQuery,
  useListOverlaysQuery,
  type OverlayElement,
} from '@smart-sentinel-eye/shared/api/overlays.api';
import { CONFLICT_FALLBACK, isStaleConflict, problemDetail } from '@smart-sentinel-eye/shared/api/problemDetail';
import { CameraFrameGrabber } from '../../CameraFrameGrabber';
import { chainView } from '../../chainView';
import { Button } from '@smart-sentinel-eye/shared/ui/primitives/Button';
import { RetryBanner } from '@smart-sentinel-eye/shared/ui/composites/RetryBanner';
import { Dialog } from '@smart-sentinel-eye/shared/ui/primitives/Dialog';
import { useDiscardQuestion } from '../../../app/useDiscardQuestion';
import { OverlayDraftForm, type OverlayEditTarget } from '../../overlays/OverlayDraftForm';
import { SELECT_CLASS, type DesignerCell, type GridDesignerValue } from '../gridDesignerModel';
import { DEFAULT_DISPLAY_SHAPE, DISPLAY_SHAPES, cellSizePx, fitWithinPx, type SizePx } from './displayShapes';
import { revisionToShow, useResolvedElements } from './shownOverlay';
import { TileFrame } from './TileFrame';
import { TileViewContext } from './TileViewContext';
import { TileViewReadout } from './TileViewReadout';
import { nearestFirst, useNeighbourStills } from './useNeighbourStills';
import { useOverlayUsage } from './useOverlayUsage';

/** The display the tile is sized on, before it is fitted into the dialog. */
const NOMINAL_DISPLAY: SizePx = { width: 1920, height: 1080 };
const PREVIEW_AREA: SizePx = { width: 800, height: 450 };

type EditSession =
  | { kind: 'viewing'; error?: unknown }
  | { kind: 'branching' }
  | { kind: 'awaitingDraft' }
  | { kind: 'editing'; target: OverlayEditTarget; live: OverlayElement[] | null };

export interface TileViewProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  /** The designer form's current grid and cells, saved or not. */
  grid: GridDesignerValue['grid'];
  cells: readonly DesignerCell[];
  cellIndex: number;
  /** The layout open in the designer; absent while it has not been saved. */
  layoutIdentifier?: string;
  onAssignOverlay: (cellIndex: number, overlayIdentifier: string) => void;
  getToken: () => Promise<string | null>;
  canEditOverlays: boolean;
}

type TileViewBodyProps = Omit<TileViewProps, 'open' | 'onOpenChange'> & {
  cell: DesignerCell;
  onClose: () => void;
  overlayIsDirty: RefObject<(() => boolean) | null>;
  /** Runs `leave`, after asking if that would drop overlay edits. */
  askBeforeLeaving: (leave: () => void) => void;
  dismissQuestion: () => void;
};

function TileViewBody({
  grid,
  cells,
  cell,
  cellIndex,
  layoutIdentifier,
  onAssignOverlay,
  getToken,
  canEditOverlays,
  onClose,
  overlayIsDirty,
  askBeforeLeaving,
  dismissQuestion,
}: TileViewBodyProps) {
  const [shapeKey, setShapeKey] = useState(DEFAULT_DISPLAY_SHAPE.key);
  const shape = DISPLAY_SHAPES.find((candidate) => candidate.key === shapeKey) ?? DEFAULT_DISPLAY_SHAPE;

  const { overlayIdentifier } = cell;
  const [session, setSession] = useState<EditSession>({ kind: 'viewing' });
  const {
    data: overlay,
    isFetching: readingOverlay,
    isError: overlayUnread,
    refetch: readOverlayAgain,
  } = useGetOverlayQuery(overlayIdentifier === '' ? skipToken : overlayIdentifier, {
    // The view links to the overlay editor in another tab, and cache tags do not cross tabs.
    refetchOnFocus: session.kind === 'viewing',
    refetchOnMountOrArgChange: true,
  });
  const { data: published } = useListOverlaysQuery('Published');
  const { revision, notice: overlayNotice } = revisionToShow(overlayIdentifier === '' ? undefined : overlay);

  const order = useMemo(() => nearestFirst(cells, cellIndex), [cells, cellIndex]);
  const queue = useNeighbourStills(order);
  const backdropFailed = queue.failed.has(cell.cameraIdentifier);

  const [branchDraft] = useBranchDraftOverlayRevisionMutation();
  const usage = useOverlayUsage({ overlayIdentifier, layoutIdentifier, cells });
  const { draft } = chainView(overlay?.revisions ?? []);

  // An existing draft is edited as it is; otherwise the published revision is branched into one,
  // so the published revision itself is never touched.
  async function startEditing() {
    if (session.kind === 'branching') return;
    if (draft === undefined && overlay !== undefined) {
      setSession({ kind: 'branching' });
      const result = await branchDraft({ overlayIdentifier, version: overlay.version });
      if ('error' in result) {
        setSession({ kind: 'viewing', error: result.error });
        return;
      }
    }
    setSession({ kind: 'awaitingDraft' });
  }
  function stopEditing() {
    setSession({ kind: 'viewing' });
  }
  // Taken once, from a settled read: the form re-seeds itself whenever this changes, and a later
  // read would replace the operator's unsaved edits.
  if (session.kind === 'awaitingDraft' && draft !== undefined && !readingOverlay) {
    setSession({
      kind: 'editing',
      target: {
        overlayIdentifier,
        revisionNumber: draft.revisionNumber,
        name: overlay?.name ?? '',
        elements: draft.elements,
      },
      live: null,
    });
  }
  function setLiveElements(live: OverlayElement[]) {
    setSession((current) => (current.kind === 'editing' && current.live !== live ? { ...current, live } : current));
  }

  const liveElements = session.kind === 'editing' ? session.live : null;
  const shownElements = useMemo<readonly OverlayElement[]>(
    () => liveElements ?? revision?.elements ?? [],
    [liveElements, revision],
  );
  const { elements, resolvers } = useResolvedElements(shownElements);

  const tile = fitWithinPx(cellSizePx(shape, grid, cell, NOMINAL_DISPLAY), PREVIEW_AREA);
  const notices = [
    overlayNotice,
    overlayIdentifier !== '' && !canEditOverlays
      ? 'You are not allowed to change overlays, so the editor is not offered.'
      : null,
    backdropFailed ? 'The camera picture could not be captured. A neutral background is shown instead.' : null,
  ].filter((notice): notice is string => notice !== null);

  return (
    <div className="flex flex-col gap-4">
      <div className="flex flex-wrap items-end gap-4">
        <Button type="button" variant="secondary" onClick={onClose}>
          Close
        </Button>
        <label className="flex flex-col gap-1 text-xs font-medium text-fg-muted">
          Display shape
          <select className={SELECT_CLASS} value={shape.key} onChange={(event) => setShapeKey(event.target.value)}>
            {DISPLAY_SHAPES.map((option) => (
              <option key={option.key} value={option.key}>
                {option.key}
              </option>
            ))}
          </select>
        </label>
        {overlayIdentifier === '' && (
          <label className="flex flex-col gap-1 text-xs font-medium text-fg-muted">
            Assign an overlay
            <select
              className={SELECT_CLASS}
              value=""
              onChange={(event) => {
                if (event.target.value !== '') onAssignOverlay(cellIndex, event.target.value);
              }}
            >
              <option value="">Choose an overlay</option>
              {(published?.published ?? []).map((option) => (
                <option key={option.overlayIdentifier} value={option.overlayIdentifier}>
                  {option.name}
                </option>
              ))}
            </select>
          </label>
        )}
      </div>

      <div data-testid="tile-view-display" data-shape={shape.key} className="flex justify-center">
        <TileFrame
          widthPx={tile.width}
          heightPx={tile.height}
          backdropUrl={queue.stills[cell.cameraIdentifier] ?? null}
          elements={elements}
        />
      </div>

      <TileViewContext
        grid={grid}
        cells={cells}
        openIndex={cellIndex}
        shape={shape}
        stills={queue.stills}
        openElements={liveElements ?? undefined}
      />

      <div role="status" className="text-sm text-fg-muted">
        {notices.map((notice) => (
          <p key={notice}>{notice}</p>
        ))}
      </div>

      {overlayIdentifier !== '' && (
        <RetryBanner
          message="Could not read this overlay."
          failed={overlayUnread}
          retrying={readingOverlay}
          onRetry={() => readOverlayAgain()}
        />
      )}

      <TileViewReadout elements={elements} />

      {overlayIdentifier !== '' && (
        <div className="flex flex-col gap-2 text-sm">
          {usage.count !== null && (
            <p>{`Used on at least ${usage.count} tile${usage.count === 1 ? '' : 's'} in layouts you can see.`}</p>
          )}
          {canEditOverlays && usage.count !== null && usage.count > 1 && (
            <p>This overlay is shared: changing it changes all of them.</p>
          )}
          {canEditOverlays && (
            <a
              className="border-b border-current font-medium text-accent-primary focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-focus-ring"
              href={
                draft === undefined
                  ? '/overlays'
                  : `/overlays/${overlayIdentifier}/revisions/${draft.revisionNumber}/edit`
              }
              target="_blank"
              rel="noreferrer"
            >
              Open in the overlay editor
            </a>
          )}
          {canEditOverlays && (session.kind === 'viewing' || session.kind === 'branching') && overlay !== undefined && (
            <div>
              <Button
                type="button"
                variant="secondary"
                unavailable={session.kind === 'branching'}
                onClick={() => void startEditing()}
              >
                Edit this overlay
              </Button>
            </div>
          )}
          {session.kind === 'viewing' && session.error !== undefined && (
            <p role="alert" className="text-accent-fault">
              {problemDetail(
                session.error,
                isStaleConflict(session.error)
                  ? CONFLICT_FALLBACK
                  : 'Could not make a draft of the overlay. Try again.',
              )}
            </p>
          )}
        </div>
      )}

      {session.kind === 'editing' && (
        <OverlayDraftForm
          editTarget={session.target}
          canvasWidthPx={tile.width}
          canvasHeightPx={(tile.width * 9) / 16}
          backdropCameraIdentifier={cell.cameraIdentifier}
          onElementsChange={setLiveElements}
          isDirtyRef={overlayIsDirty}
          onDone={() => {
            dismissQuestion();
            stopEditing();
          }}
          onCancel={() => askBeforeLeaving(stopEditing)}
        />
      )}

      {resolvers}
      {queue.capturingCamera !== null && (
        <CameraFrameGrabber
          key={queue.capturingCamera}
          cameraIdentifier={queue.capturingCamera}
          getToken={getToken}
          onCaptured={queue.onCaptured}
          onFailed={queue.onFailed}
        />
      )}
    </div>
  );
}

/**
 * The body is mounted only while the dialog is open, so closing releases the capture and the
 * picture, and reopening starts a fresh one. The key restarts it if the tile's camera changes.
 */
export function TileView({ open, onOpenChange, cells, cellIndex, ...rest }: TileViewProps) {
  const { askBefore, dismiss, question } = useDiscardQuestion();
  const overlayIsDirty = useRef<() => boolean>(null);
  const cell = cells[cellIndex];
  if (cell === undefined) return null;

  const askBeforeLeaving = (leave: () => void) => askBefore(overlayIsDirty.current?.() ?? false, leave);
  const close = () => askBeforeLeaving(() => onOpenChange(false));
  return (
    <Dialog
      open={open}
      onOpenChange={(next) => {
        if (!next) close();
      }}
      title="Tile view"
      description="The tile as it appears on the wall."
      size="wide"
      onEscapeKeyDown={(event) => {
        // The overlay's fields use Escape to drop what was typed in them; closing would discard every edit.
        if (event.target instanceof HTMLElement && event.target.matches('input')) event.preventDefault();
      }}
    >
      {open && (
        <TileViewBody
          key={cell.cameraIdentifier}
          cell={cell}
          cells={cells}
          cellIndex={cellIndex}
          onClose={close}
          overlayIsDirty={overlayIsDirty}
          askBeforeLeaving={askBeforeLeaving}
          dismissQuestion={dismiss}
          {...rest}
        />
      )}
      {question}
    </Dialog>
  );
}
