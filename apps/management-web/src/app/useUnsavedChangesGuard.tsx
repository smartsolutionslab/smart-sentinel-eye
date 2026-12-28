import { useEffect, useRef, useState } from 'react';
import { useBlocker } from 'react-router-dom';
import { DiscardChangesDialog } from './DiscardChangesDialog';
import { hasUnsavedChanges } from './unsavedChanges';

/**
 * Asks before in-app navigation, reload or close would drop an editor's changes. Mounted once, in the shell.
 * `beforeLeaving` covers a departure the router never sees, such as signing out.
 */
export function useUnsavedChangesGuard() {
  const blocker = useBlocker(
    ({ currentLocation, nextLocation }) => currentLocation.pathname !== nextLocation.pathname && hasUnsavedChanges(),
  );
  const [departure, setDeparture] = useState<(() => void) | null>(null);
  const discarded = useRef(false);

  useEffect(() => {
    const controller = new AbortController();
    window.addEventListener(
      'beforeunload',
      (event) => {
        if (!discarded.current && hasUnsavedChanges()) event.preventDefault();
      },
      { signal: controller.signal },
    );
    return () => controller.abort();
  }, []);

  function beforeLeaving(leave: () => void) {
    if (hasUnsavedChanges()) setDeparture(() => leave);
    else leave();
  }

  function keepEditing() {
    setDeparture(null);
    if (blocker.state === 'blocked') blocker.reset();
  }

  function discard() {
    if (departure !== null) {
      // The redirect can start before the editor unmounts; the browser must not ask a second time.
      discarded.current = true;
      setDeparture(null);
      departure();
    } else if (blocker.state === 'blocked') {
      blocker.proceed();
    }
  }

  const dialog = (
    <DiscardChangesDialog
      open={departure !== null || blocker.state === 'blocked'}
      onKeepEditing={keepEditing}
      onDiscard={discard}
    />
  );

  return { beforeLeaving, dialog };
}
