import {
  OverlayLabel,
  OverlayShape,
  type CameraViewerOverlay,
} from '@smart-sentinel-eye/shared/ui/composites/CameraViewer';
import { viewerBoxPx } from './displayShapes';

interface TileFrameProps {
  widthPx: number;
  heightPx: number;
  /** The captured picture of the tile's camera; `null` shows a neutral backdrop. */
  backdropUrl: string | null;
  elements: readonly CameraViewerOverlay[] | undefined;
}

/**
 * One wall tile at a pixel size: the largest 16:9 viewer box that fits, centred, as on the wall.
 * The elements are the wall's own overlay rendering, so placement and `cqw` text scaling match
 * by construction.
 */
export function TileFrame({ widthPx, heightPx, backdropUrl, elements }: TileFrameProps) {
  const { width, height, left, top } = viewerBoxPx({ width: widthPx, height: heightPx });
  return (
    <div
      data-testid="tile-frame"
      className="relative overflow-hidden"
      style={{ width: `${widthPx}px`, height: `${heightPx}px` }}
    >
      <div
        data-testid="tile-frame-viewer"
        className="absolute overflow-hidden @container"
        style={{ left: `${left}px`, top: `${top}px`, width: `${width}px`, height: `${height}px` }}
      >
        {backdropUrl === null ? (
          <div data-testid="tile-frame-backdrop-neutral" className="absolute inset-0 bg-bg-video" />
        ) : (
          <img
            data-testid="tile-frame-backdrop"
            src={backdropUrl}
            alt=""
            className="absolute inset-0 h-full w-full object-contain"
          />
        )}
        {elements?.map((element, ordinal) =>
          element.kind === 'Text' ? (
            <OverlayLabel key={ordinal} overlay={element} />
          ) : (
            <OverlayShape key={ordinal} overlay={element} />
          ),
        )}
      </div>
    </div>
  );
}
