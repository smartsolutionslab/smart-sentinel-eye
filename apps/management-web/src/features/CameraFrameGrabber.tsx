import { useState } from 'react';
import { useGetStreamQuery } from '@smart-sentinel-eye/shared/api/streams.api';
import { FrameGrabber } from '@smart-sentinel-eye/shared/ui/composites/FrameGrabber';

/** `FrameGrabber` takes the stream as a prop (ADR-0169); this wrapper reads it, below a store provider. */
export function CameraFrameGrabber({
  cameraIdentifier,
  getToken,
  onCaptured,
  onFailed,
}: {
  cameraIdentifier: string;
  getToken: () => Promise<string | null>;
  onCaptured: (dataUrl: string) => void;
  onFailed: () => void;
}) {
  const [mountedAt] = useState(() => Date.now());
  const { currentData, fulfilledTimeStamp } = useGetStreamQuery(cameraIdentifier, { refetchOnMountOrArgChange: true });
  // The cached answer is still handed out during the re-read; an old "offline" would fail this capture at once.
  const stream = fulfilledTimeStamp !== undefined && fulfilledTimeStamp >= mountedAt ? currentData : undefined;
  return (
    <FrameGrabber
      cameraIdentifier={cameraIdentifier}
      stream={stream}
      getToken={getToken}
      onCaptured={onCaptured}
      onFailed={onFailed}
    />
  );
}
