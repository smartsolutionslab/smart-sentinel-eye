import { useCallback, useState } from 'react';
import type { OverlayGeometryField } from './OverlayGeometryFields';

export type RefusedField = OverlayGeometryField | 'color';

/** The typed text of each field of one element that was refused. */
export type RefusedDrafts = Partial<Record<RefusedField, string>>;

export interface RefusedDraftsProps {
  /** A host that must outlive the editor, or gate a save on it, holds these itself. */
  refused?: RefusedDrafts;
  /** `null` once the field no longer holds a refused value. */
  onRefusedChange?: (field: RefusedField, text: string | null) => void;
}

export function withRefused(drafts: RefusedDrafts, field: RefusedField, text: string | null): RefusedDrafts {
  const next = { ...drafts };
  if (text === null) delete next[field];
  else next[field] = text;
  return next;
}

export function useRefusedDrafts({ refused, onRefusedChange }: RefusedDraftsProps) {
  const [own, setOwn] = useState<RefusedDrafts>({});
  const report = useCallback(
    (field: RefusedField, text: string | null) => {
      if (onRefusedChange !== undefined) onRefusedChange(field, text);
      else setOwn((previous) => withRefused(previous, field, text));
    },
    [onRefusedChange],
  );
  return [refused ?? own, report] as const;
}
