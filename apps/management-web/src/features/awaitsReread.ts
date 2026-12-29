export interface WriteState {
  isSuccess?: boolean;
  originalArgs?: unknown;
}

/**
 * True while a list is read again and still shows a row at the version a write has replaced: acting on that
 * row would be refused as someone else's change. An ordinary re-read shows no such row.
 */
export function awaitsReread<TWrite>(
  listFetching: boolean,
  writes: readonly WriteState[],
  stillShows: (write: TWrite) => boolean,
): boolean {
  return listFetching && writes.some((write) => write.isSuccess === true && stillShows(write.originalArgs as TWrite));
}
