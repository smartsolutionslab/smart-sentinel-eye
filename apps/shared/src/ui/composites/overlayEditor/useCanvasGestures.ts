import { useCallback, useState } from 'react';
import type { OverlayGeometry } from '../OverlayGeometryFields';
import type { Boundary } from '../useOverlayEditHistory';
import { clamp01, clampSize } from './overlayGeometry';

interface CanvasGesturesInput {
  emitNormalized: (nextX: number, nextY: number, nextWidth: number, nextHeight: number, boundary: Boundary) => void;
  canvasWidthPx: number;
  canvasHeightPx: number;
  normalizedX: number;
  normalizedY: number;
  normalizedWidth: number;
  normalizedHeight: number;
}

interface PixelPosition {
  x: number;
  y: number;
}

interface PixelSize {
  offsetWidth: number;
  offsetHeight: number;
}

export function useCanvasGestures({
  emitNormalized,
  canvasWidthPx,
  canvasHeightPx,
  normalizedX,
  normalizedY,
  normalizedWidth,
  normalizedHeight,
}: CanvasGesturesInput) {
  // Spec 151 FR-013/FR-014: the live readout. `onDrag`/`onResize` hold the
  // in-flight geometry in local state, through the same `clamp01`/`clampSize`
  // the stop handlers use (via `emitNormalized`), so the readout never shows
  // a number the release would not produce. `onChange` does not fire from
  // either — only the two existing `*Stop` handlers below call it,
  // unchanged, and then clear this back to `null` (FR-014: "discarded when
  // the gesture ends" — spec.md:217).
  // `OverlayGeometryFields` then falls back to the `value` prop, which in the
  // real, controlled `OverlayDraftForm.tsx` (a `<Controller>`) is updated
  // by this same `onChange` on the very next render, so the field keeps
  // reading correctly across the handoff.
  const [preview, setPreview] = useState<OverlayGeometry | null>(null);

  const showPreview = useCallback(
    ({ x, y, width, height }: OverlayGeometry) =>
      setPreview({ x: clamp01(x), y: clamp01(y), width: clampSize(width), height: clampSize(height) }),
    [],
  );

  const commitGeometry = useCallback(
    ({ x, y, width, height }: OverlayGeometry) => {
      emitNormalized(x, y, width, height, 'atomic');
      setPreview(null);
    },
    [emitNormalized],
  );

  // A size the gesture did not change comes from the stored value, never from the pixels on screen:
  // those are raised to a grabbable minimum.
  // Nor does a position: pixels divided back do not always give the stored number, and a plain click
  // would then count as an edit.
  const movedTo = useCallback(
    (position: PixelPosition): OverlayGeometry => ({
      x: position.x === normalizedX * canvasWidthPx ? normalizedX : position.x / canvasWidthPx,
      y: position.y === normalizedY * canvasHeightPx ? normalizedY : position.y / canvasHeightPx,
      width: normalizedWidth,
      height: normalizedHeight,
    }),
    [canvasWidthPx, canvasHeightPx, normalizedX, normalizedY, normalizedWidth, normalizedHeight],
  );

  const resizedTo = useCallback(
    (direction: string, ref: PixelSize, position: PixelPosition): OverlayGeometry => ({
      ...movedTo(position),
      ...(/left|right/i.test(direction) && { width: ref.offsetWidth / canvasWidthPx }),
      ...(/top|bottom/i.test(direction) && { height: ref.offsetHeight / canvasHeightPx }),
    }),
    [canvasWidthPx, canvasHeightPx, movedTo],
  );

  const handleDrag = useCallback(
    (_e: unknown, data: PixelPosition) => showPreview(movedTo(data)),
    [showPreview, movedTo],
  );

  const handleDragStop = useCallback(
    (_e: unknown, data: PixelPosition) => commitGeometry(movedTo(data)),
    [commitGeometry, movedTo],
  );

  const handleResize = useCallback(
    (_e: unknown, direction: string, ref: PixelSize, _delta: unknown, position: PixelPosition) =>
      showPreview(resizedTo(direction, ref, position)),
    [showPreview, resizedTo],
  );

  const handleResizeStop = useCallback(
    (_e: unknown, direction: string, ref: PixelSize, _delta: unknown, position: PixelPosition) =>
      commitGeometry(resizedTo(direction, ref, position)),
    [commitGeometry, resizedTo],
  );

  return { preview, handleDrag, handleDragStop, handleResize, handleResizeStop };
}
