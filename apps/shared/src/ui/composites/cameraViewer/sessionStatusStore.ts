import { logResilienceEvent } from '../../../observability/resilienceLog';
import type { CameraViewerStatus } from '../useWhepSession';

export interface SessionStatus {
  status: CameraViewerStatus;
  errorMessage: string | null;
}

/**
 * The only owner of a tile's session status. It is not React state, so that effects and connection callbacks can read
 * and log a transition the moment it happens, before React has rendered it.
 */
export function createSessionStatusStore() {
  let current: SessionStatus = { status: 'idle', errorMessage: null };
  const listeners = new Set<() => void>();

  return {
    read: (): SessionStatus => current,
    subscribe(listener: () => void): () => void {
      listeners.add(listener);
      return () => {
        listeners.delete(listener);
      };
    },
    /** Returns whether the status changed. A new message on the same status is published, not logged. */
    transitionTo(next: CameraViewerStatus, errorMessage: string | null, cameraIdentifier: string): boolean {
      const previous = current;
      if (previous.status === next && previous.errorMessage === errorMessage) return false;
      const changed = previous.status !== next;
      if (changed) logResilienceEvent('stream', `${previous.status}→${next}`, { cameraIdentifier });
      current = { status: next, errorMessage };
      listeners.forEach((listener) => listener());
      return changed;
    },
  };
}
