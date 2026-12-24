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
  const { currentData: stream } = useGetStreamQuery(cameraIdentifier);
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
