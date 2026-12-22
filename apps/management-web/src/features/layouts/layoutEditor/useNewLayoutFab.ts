import { useRef, useState, type ComponentRef, type RefObject } from 'react';
import { useAssignedFabs } from '@smart-sentinel-eye/shared/hooks';

export const MISSING_FAB_MESSAGE = 'Choose which fab this layout belongs to.';

export interface NewLayoutFab {
  fabs: readonly string[];
  mustChoose: boolean;
  fabId: string;
  fabError: string | null;
  fabSelectRef: RefObject<ComponentRef<'select'> | null>;
  choose: (fab: string) => void;
  /** Sets the error and answers false when a fab must be named and none is. */
  confirm: () => boolean;
  /** `{ fabId }` when the operator must name one, otherwise `{}`: the server infers a single fab. */
  fabArgument: () => { fabId?: string };
  clear: () => void;
}

// An operator in one fab has it inferred; one in several must choose, because the server refuses to guess.
export function useNewLayoutFab(open: boolean): NewLayoutFab {
  const fabs = useAssignedFabs();
  const mustChoose = fabs.length > 1;
  const [fabId, setFabId] = useState('');
  const [fabError, setFabError] = useState<string | null>(null);
  const fabSelectRef = useRef<ComponentRef<'select'>>(null);

  // Cleared during render, not in an effect: react-hooks/set-state-in-effect forbids the effect.
  const [wasOpen, setWasOpen] = useState(open);
  if (open !== wasOpen) {
    setWasOpen(open);
    if (!open) {
      setFabId('');
      setFabError(null);
    }
  }

  return {
    fabs,
    mustChoose,
    fabId,
    fabError,
    fabSelectRef,
    choose: (fab) => {
      setFabId(fab);
      setFabError(null);
    },
    confirm: () => {
      if (mustChoose && fabId === '') {
        setFabError(MISSING_FAB_MESSAGE);
        fabSelectRef.current?.focus();
        return false;
      }
      setFabError(null);
      return true;
    },
    fabArgument: () => (mustChoose ? { fabId } : {}),
    clear: () => {
      setFabId('');
      setFabError(null);
    },
  };
}
