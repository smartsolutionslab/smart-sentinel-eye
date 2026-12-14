import type {
  LayoutRevisionArchivedMessage,
  LayoutRevisionPublishedMessage,
} from '@smart-sentinel-eye/shared/realtime/layoutHub';

/**
 * Plain builders for the layout frames and for what RTK's `refetch()` returns, shared by the LayoutGrid tests
 * that fire a layout frame. No `vi.mock` here: factories are hoisted per test file.
 */

export function archivedFrame(layout: string, revisionNumber: number): LayoutRevisionArchivedMessage {
  return { layout, revisionNumber, archivedAt: '2026-05-26T10:00:00Z' };
}

export function publishedFrame(layout: string, revisionNumber: number): LayoutRevisionPublishedMessage {
  return { layout, revisionNumber, name: 'Line-1', publishedAt: '2026-05-26T10:00:00Z' };
}

export interface RefetchAnswer {
  requestId: string;
  fulfilledTimeStamp?: number;
}

export type RefetchResult = Promise<RefetchAnswer> & { requestId: string };

/** What `refetch()` returns: the promise of the read that actually ran, carrying the id of the request it dispatched. */
export function refetchResult(own: string, answer: Partial<RefetchAnswer> = {}): RefetchResult {
  return Object.assign(Promise.resolve({ requestId: own, ...answer }), { requestId: own });
}

/** A `refetch()` result whose answer the test supplies, for a read that settles only when the test says so. */
export function deferredRefetchResult(own: string): {
  result: RefetchResult;
  answer: (state: Partial<RefetchAnswer>) => void;
} {
  let resolve: (state: RefetchAnswer) => void = () => undefined;
  const promise = new Promise<RefetchAnswer>((resolver) => {
    resolve = resolver;
  });
  return {
    result: Object.assign(promise, { requestId: own }),
    answer: (state) => resolve({ requestId: own, ...state }),
  };
}
