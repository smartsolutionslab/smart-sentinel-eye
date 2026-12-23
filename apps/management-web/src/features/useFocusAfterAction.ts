import { type ComponentRef, useEffect, useRef, useState } from 'react';
import { chainView, type ChainRevision } from './chainView';

interface Intent {
  key: string;
  // The revision whose action control the request takes away.
  takes: 'live' | 'draft';
  // The revision acted on and its state then: the control is gone once that revision has left it.
  revisionNumber: number | undefined;
  state: ChainRevision['state'] | undefined;
  refused: boolean;
}

interface Row {
  key: string;
  revisions: ChainRevision[];
}

// Once a confirmed or one-click row action has taken its own control, focus would fall to <body>;
// this moves it to the row's name, or to the page heading if the row has left the list.
export function useFocusAfterAction(rows: Row[], focusHeading: () => void, listFetching: boolean) {
  const rowNames = useRef(new Map<string, ComponentRef<'h2'>>());
  const [intent, setIntent] = useState<Intent | null>(null);
  const settled = useRef<Intent | null>(null);
  const sawRefetch = useRef(false);

  useEffect(() => {
    if (intent === null || settled.current === intent) return;
    // A refusal still refetches the list, which can take the control away; it is inert until that read has been seen.
    if (intent.refused) {
      if (listFetching) sawRefetch.current = true;
      if (listFetching || !sawRefetch.current) return;
    }
    const row = rows.find((candidate) => candidate.key === intent.key);
    const acted = row?.revisions.find((revision) => revision.revisionNumber === intent.revisionNumber);
    if (acted !== undefined && acted.state === intent.state) {
      if (intent.refused) settled.current = intent;
      return;
    }
    settled.current = intent;
    if (!focusIsFree()) return;
    const rowName = rowNames.current.get(intent.key);
    if (rowName === undefined) focusHeading();
    else rowName.focus();
  });

  const track = (key: string, takes: Intent['takes'], request: PromiseLike<object>) => {
    const row = rows.find((candidate) => candidate.key === key);
    const acted = row === undefined ? undefined : chainView(row.revisions)[takes];
    const own: Intent = {
      key,
      takes,
      revisionNumber: acted?.revisionNumber,
      state: acted?.state,
      refused: false,
    };
    sawRefetch.current = false;
    setIntent(own);
    void request.then((result) => {
      if ('error' in result) setIntent((current) => (current === own ? { ...own, refused: true } : current));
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
