import { skipToken } from '@reduxjs/toolkit/query/react';
import { useGetLayoutQuery } from '@smart-sentinel-eye/shared/api/layouts.api';

export function useLayoutChain(layoutIdentifier: string | undefined) {
  // The If-Match version has to be the chain's *current* one (ADR-0113), and the
  // designer's tiles come from this same read: tiles from anywhere else, under a
  // version from here, would overwrite whatever that other source had missed.
  // Reading it back rather than inferring "+1" keeps the client from doing
  // arithmetic on server state -- and still fails correctly if another operator
  // moves the chain while the dialog is open.
  //
  // `currentData`, never `data` (spec 153): `data` is RTK Query's last
  // successful result for ANY argument this hook has ever been called with,
  // so it survives a `skipToken` step and an argument change. This dialog
  // stays permanently mounted in `LayoutsPage` and is driven
  // `editTarget: A -> undefined -> B` on the same component -- not an
  // unmount and a fresh mount -- so `data` would hand layout B's dialog
  // layout A's chain, including A's version, before B's own GET has ever
  // answered. `currentData` resets on both, which is what "re-read", not
  // "reused", requires.
  //
  // `refetchOnMountOrArgChange` is load-bearing: Edit draft writes nothing,
  // so nothing invalidates the chain before the dialog opens, and a reopen
  // inside the 60s cache window re-reads only because of this option.
  const {
    currentData: currentChain,
    isError: chainFailed,
    isFetching: chainFetching,
    requestId,
    refetch: refetchChain,
  } = useGetLayoutQuery(layoutIdentifier ?? skipToken, { refetchOnMountOrArgChange: true });
  return { currentChain, chainFailed, chainFetching, requestId, refetchChain };
}
