import { type ComponentRef, useEffect, useRef, useState } from 'react';
import { chainView, type ChainRevision } from './chainView';

interface Intent {
  key: string;
  // The revision whose action control the request takes away.
  takes: 'live' | 'draft';
}

interface Row {
  key: string;
  revisions: ChainRevision[];
}

// Once a confirmed or one-click row action has taken its own control, focus would fall to <body>;
// this moves it to the row's name, or to the page heading if the row has left the list.
export function useFocusAfterAction(rows: Row[], focusHeading: () => void) {
  const rowNames = useRef(new Map<string, ComponentRef<'h2'>>());
  const [intent, setIntent] = useState<Intent | null>(null);
  const settled = useRef<Intent | null>(null);

  useEffect(() => {
    if (intent === null || settled.current === intent) return;
    const row = rows.find((candidate) => candidate.key === intent.key);
    if (row !== undefined && chainView(row.revisions)[intent.takes] !== undefined) return;
    settled.current = intent;
    if (!focusIsFree()) return;
    const rowName = rowNames.current.get(intent.key);
    if (rowName === undefined) focusHeading();
    else rowName.focus();
  });

  // A refused action never takes the control away, so its intent must not outlive it.
  const track = (key: string, takes: Intent['takes'], request: PromiseLike<object>) => {
    const own: Intent = { key, takes };
    setIntent(own);
    void request.then((result) => {
      if ('error' in result) setIntent((current) => (current === own ? null : current));
    });
  };

  const rowNameRef = (key: string) => (element: ComponentRef<'h2'> | null) => {
    if (element === null) rowNames.current.delete(key);
    else rowNames.current.set(key, element);
  };

  return { track, rowNameRef };
}

// A confirmation that is still closing holds focus, and on unmount returns it to a button that may already be gone.
function focusIsFree(): boolean {
  const active = document.activeElement;
  return (
    active === null || active === document.body || active.closest('[role="alertdialog"][data-state="closed"]') !== null
  );
}
