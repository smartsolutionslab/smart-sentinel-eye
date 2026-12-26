import { useGetStreamQuery } from '@smart-sentinel-eye/shared/api/streams.api';
import { CameraViewer } from '@smart-sentinel-eye/shared/ui/composites/CameraViewer';
import type { CameraViewerProps } from '@smart-sentinel-eye/shared/ui/composites/CameraViewer';

/**
 * `CameraViewer` stopped calling `useGetStreamQuery` itself (ADR-0169, #2846):
 * a composite under `apps/shared/src/ui/composites/**` may not depend on a
 * Redux store. This is the per-tile seam that supplies it instead — a thin
 * wrapper so the 5 s stream poll re-renders only this component, not `Tile`,
 * keeping the render topology a 250-tile wall had before the split.
 */
export function CameraTile(props: Omit<CameraViewerProps, 'stream' | 'queryError'>) {
  // `currentData`, not `data`: `data` keeps the previous camera's stream until the new one answers.
  const { currentData: stream, error, refetch } = useGetStreamQuery(props.cameraIdentifier, { pollingInterval: 5000 });
  // A WHEP 401 re-reads the stream, whose own 401 handling renews the session or ends it.
  return <CameraViewer {...props} stream={stream} queryError={error} onUnauthorized={() => void refetch()} />;
}
