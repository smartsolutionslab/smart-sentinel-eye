import { useEffect, useLayoutEffect, useRef } from 'react';

type DirtyCheck = () => boolean;

// Editors register here and one guard asks: a router honours a single blocker, and editors can be nested.
const checks = new Set<DirtyCheck>();

export const hasUnsavedChanges = (): boolean => [...checks].some((check) => check());

/** `isDirty` is read when leaving is attempted, not on render, so a save that just reset the form counts at once. */
export function useUnsavedChanges(isDirty: DirtyCheck): void {
  const latest = useRef(isDirty);
  useLayoutEffect(() => {
    latest.current = isDirty;
  });
  useEffect(() => {
    const check = () => latest.current();
    checks.add(check);
    return () => {
      checks.delete(check);
    };
  }, []);
}
