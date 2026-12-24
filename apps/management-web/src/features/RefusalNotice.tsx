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
  onReload: () => void;
}

/** Why a list page's last change was refused. */
export function RefusalNotice({ error, onReload }: RefusalNoticeProps) {
  if (error === undefined) return null;
  return (
    <FaultNotice>
      {problemDetail(error, isStaleConflict(error) ? CONFLICT_FALLBACK : 'Could not apply that change.')}{' '}
      {/* Reload, never retry: a retry replays the same stale intent over whoever wrote in between. */}
      {isConflict(error) && <LinkButton onClick={onReload}>Reload</LinkButton>}
    </FaultNotice>
  );
}
