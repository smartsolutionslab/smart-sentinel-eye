import { useRef, useState, type ComponentRef } from 'react';
import {
  CONFLICT_FALLBACK,
  isConflict,
  isStaleConflict,
  problemDetail,
} from '@smart-sentinel-eye/shared/api/problemDetail';
import { FaultNotice } from '@smart-sentinel-eye/shared/ui/composites/FaultNotice';
import { LinkButton } from '@smart-sentinel-eye/shared/ui/primitives/LinkButton';

interface RefusalNoticeProps {
  /** The refused change, or `undefined` when nothing was refused. */
  error: unknown;
  onReload: () => PromiseLike<{ isError: boolean }>;
  focusHeading: () => void;
}

/** Why a list page's last change was refused. */
export function RefusalNotice({ error, onReload, focusHeading }: RefusalNoticeProps) {
  const [reloaded, setReloaded] = useState<unknown>(undefined);
  const reloadRef = useRef<ComponentRef<'button'>>(null);
  if (error === undefined || error === reloaded) return null;

  const reload = async () => {
    const { isError } = await onReload();
    if (isError) return;
    // The button goes with the notice; focus the operator has moved elsewhere meanwhile stays there.
    if (document.activeElement === reloadRef.current) focusHeading();
    setReloaded(error);
  };
  return (
    <FaultNotice>
      {problemDetail(error, isStaleConflict(error) ? CONFLICT_FALLBACK : 'Could not apply that change.')}{' '}
      {/* Reload, never retry: a retry replays the same stale intent over whoever wrote in between. */}
      {isConflict(error) && (
        <LinkButton ref={reloadRef} onClick={() => void reload()}>
          Reload
        </LinkButton>
      )}
    </FaultNotice>
  );
}
