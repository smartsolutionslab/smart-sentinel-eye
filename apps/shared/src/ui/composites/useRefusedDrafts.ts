import { useCallback, useState } from 'react';
import type { OverlayGeometryField } from './OverlayGeometryFields';
import type { OverlayEditorValue } from './useOverlayEditHistory';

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

/**
 * Reports every change of `value` to `onChange`, and gives up a refused text once its field changed by another
 * route: after a drag, an arrow key or an undo it describes a value the element no longer has.
 */
export function useChangeDroppingRefusals<T extends OverlayEditorValue>(
  value: T,
  onChange: (next: T) => void,
  [refused, setRefused]: ReturnType<typeof useRefusedDrafts>,
) {
  return useCallback(
    (next: T) => {
      for (const field of Object.keys(refused) as RefusedField[]) {
        if (next[field] !== value[field]) setRefused(field, null);
      }
      onChange(next);
    },
    [value, onChange, refused, setRefused],
  );
}
