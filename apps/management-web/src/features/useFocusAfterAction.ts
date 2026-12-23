import { useEffect, useRef, useState } from 'react';
import { chainView, type ChainRevision } from './chainView';

interface Intent<THeld> {
  key: string;
  held: THeld;
  refused: boolean;
}

interface Row {
  key: string;
  revisions: ChainRevision[];
}

// What a revision row's request took away: the revision acted on and its state then.
interface HeldRevision {
  revisionNumber: number | undefined;
  state: ChainRevision['state'] | undefined;
}

// Once a confirmed or one-click row action has taken its own control, focus would fall to <body>;
// this moves it to the row's name, or to the page heading if the row has left the list.
function useFocusWhenControlGone<THeld>(
  stillOffered: (key: string, held: THeld) => boolean,
  focusHeading: () => void,
  listFetching: boolean,
) {
  const rowNames = useRef(new Map<string, HTMLElement>());
  const [intent, setIntent] = useState<Intent<THeld> | null>(null);
  const settled = useRef<Intent<THeld> | null>(null);
  const sawRefetch = useRef(false);

  useEffect(() => {
    if (intent === null || settled.current === intent) return;
    // A refusal still refetches the list, which can take the control away; it is inert until that read has been seen.
    if (intent.refused) {
      if (listFetching) sawRefetch.current = true;
      if (listFetching || !sawRefetch.current) return;
    }
    if (stillOffered(intent.key, intent.held)) {
      if (intent.refused) settled.current = intent;
      return;
    }
    settled.current = intent;
    if (!focusIsFree()) return;
    const rowName = rowNames.current.get(intent.key);
    if (rowName === undefined) focusHeading();
    else rowName.focus();
  });

  const track = (key: string, held: THeld, request: PromiseLike<object>) => {
    const own: Intent<THeld> = { key, held, refused: false };
    sawRefetch.current = false;
    setIntent(own);
    void request.then((result) => {
      if ('error' in result) setIntent((current) => (current === own ? { ...own, refused: true } : current));
    });
  };

  const rowNameRef = (key: string) => (element: HTMLElement | null) => {
    if (element === null) rowNames.current.delete(key);
    else rowNames.current.set(key, element);
  };

  return { track, rowNameRef };
}

// For a chain of revisions: the control is gone once the revision acted on has left the state it was in.
export function useFocusAfterAction(rows: Row[], focusHeading: () => void, listFetching: boolean) {
  const { track, rowNameRef } = useFocusWhenControlGone<HeldRevision>(
    (key, held) => {
      const row = rows.find((candidate) => candidate.key === key);
      const acted = row?.revisions.find((revision) => revision.revisionNumber === held.revisionNumber);
      return acted !== undefined && acted.state === held.state;
    },
    focusHeading,
    listFetching,
  );

  const trackRevision = (key: string, takes: 'live' | 'draft', request: PromiseLike<object>) => {
    const row = rows.find((candidate) => candidate.key === key);
    const acted = row === undefined ? undefined : chainView(row.revisions)[takes];
    track(key, { revisionNumber: acted?.revisionNumber, state: acted?.state }, request);
  };

  return { track: trackRevision, rowNameRef };
}

// For a flat row that carries one state: the control is gone once the row has left the state it was in.
export function useFocusAfterStateAction(
  rows: Array<{ key: string; state: string }>,
  focusHeading: () => void,
  listFetching: boolean,
) {
  // `state` is the one the operator was shown when they asked, not whatever the list says at confirmation.
  return useFocusWhenControlGone<string>(
    (key, held) => rows.find((candidate) => candidate.key === key)?.state === held,
    focusHeading,
    listFetching,
  );
}

// A confirmation that is still closing holds focus, and on unmount returns it to a button that may already be gone.
function focusIsFree(): boolean {
  const active = document.activeElement;
  return (
    active === null || active === document.body || active.closest('[role="alertdialog"][data-state="closed"]') !== null
  );
}
