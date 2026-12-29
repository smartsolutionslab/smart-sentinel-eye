import { useEffect, useRef, useState } from 'react';
import { useGetLayoutQuery } from '@smart-sentinel-eye/shared/api/layouts.api';
import { useRetryUntilLoaded } from '../../recovery/useRetryUntilLoaded';
import { buildGridItems } from '../wallGrid';

export function useLayoutData(layoutIdentifier: string) {
  const query = useGetLayoutQuery(layoutIdentifier, {
    skip: layoutIdentifier === '',
    // The answer kept from the last visit can predate a republish.
    refetchOnMountOrArgChange: true,
  });
  const { error, refetch, currentData, fulfilledTimeStamp } = query;
  // RTK's `data` is the latest result for any argument, so after an identifier change it is the previous layout;
  // once the identifier has moved, only the per-argument `currentData` may be shown.
  // Adjusted during render (react.dev "you might not need an effect"): a ref cannot be read here.
  const [seenIdentifier, setSeenIdentifier] = useState(layoutIdentifier);
  const [identifierMoved, setIdentifierMoved] = useState(false);
  const [keptAnswer, setKeptAnswer] = useState(fulfilledTimeStamp);
  if (seenIdentifier !== layoutIdentifier) {
    setSeenIdentifier(layoutIdentifier);
    setIdentifierMoved(true);
    setKeptAnswer(fulfilledTimeStamp);
  }
  const data = identifierMoved ? currentData : query.data;
  // A failed load shows the fallback even while a ladder retry is in flight (RTK reports isLoading again then);
  // a moved identifier still fetching its first result is loading although RTK, holding a last result, says otherwise.
  // An answer kept from the last visit, or one being re-read, does not yet say that nothing is published. The first
  // render shows the kept one before RTK reports the re-read as under way.
  const answerIsKept = keptAnswer !== undefined && keptAnswer === fulfilledTimeStamp;
  const published = data?.revisions.find((revision) => revision.state === 'Published');
  const isLoading =
    (query.isLoading || (published === undefined && (query.isFetching === true || answerIsKept))) &&
    error === undefined;

  const [rereadMark, setRereadMark] = useState<{ past: number | undefined; fromFrame: boolean } | null>(null);
  const rereadOwed = rereadMark !== null && rereadMark.past === fulfilledTimeStamp;
  // The frame's mark comes from the last committed render, which can predate the store: re-take it from the first
  // render that shows it, so a fulfilment that landed in that gap does not count as the frame's own read.
  if (rereadMark?.fromFrame === true) {
    setRereadMark({ past: fulfilledTimeStamp, fromFrame: false });
  }
  const mounted = useRef(false);
  useEffect(() => {
    mounted.current = true;
    return () => {
      mounted.current = false;
    };
  }, []);

  const rereadLayout = () => {
    setRereadMark({ past: fulfilledTimeStamp, fromFrame: true });
    const request = refetch();
    void request.then((answer) => {
      // RTK answers a refetch with the read already in flight, which may predate the frame's commit.
      if (!mounted.current || answer.requestId === request.requestId) {
        return;
      }
      setRereadMark({ past: answer.fulfilledTimeStamp, fromFrame: false });
      void refetch();
    });
  };

  // Held data with nothing published shows no grid, and the screen leaves only once the read answers; retry it.
  useRetryUntilLoaded({
    query: 'layout',
    identifier: layoutIdentifier,
    error,
    data,
    refetch,
    owed: rereadOwed,
    retryWhileHeld: data !== undefined && published === undefined,
  });

  const tiles = published?.tiles ?? [];
  const items = published === undefined ? [] : buildGridItems(published.gridRows, published.gridCols, tiles);

  // ADR-0145: the wall's fab is *derived* from the layout it displays — never
  // chosen, never inferred from the token, never held as session state. It is
  // both the fab the opening label resolves in and the fab a pushed frame has
  // to carry to be applied. `undefined` while the layout is still loading —
  // and both hub handlers in useOverlayHubHandlers read it through `namedFab`,
  // which classifies that `undefined` (and any blank or whitespace-only fab)
  // as "no fab", so every frame is dropped in that window by the guard, not
  // by coincidence of equality.
  //
  // `undefined` rather than a `''` sentinel, because unmatchability has to
  // hold on both halves of this. `namedFab` is what actually enforces that:
  // it classifies `undefined`, `''`, and any whitespace-only fab alike as
  // "no fab", so none of them can equal another absent fab — no bare `!==`
  // is trusted to get this right on its own. On the snapshot query's *query
  // string*, though, an empty or whitespace fab is maximally permissive: the
  // server reads it as "resolve across every fab I hold" and answers with
  // whichever sorts first, which is the defect this filter exists to close.
  // `undefined` cannot reach that query at all, since
  // `OverlaySnapshotInput.fabId` is a required `string`. Any future default
  // has to keep that unmatchability on both halves.
  const wallFab = data?.fab;

  return { data, isLoading, error, refetch, rereadLayout, published, tiles, items, wallFab };
}
