import { awaitsReread, type WriteState } from './awaitsReread';
import { latestRefusal } from './latestRefusal';

interface MutationState extends WriteState {
  isLoading: boolean;
  error?: unknown;
  startedTimeStamp?: number;
}

/** What a chain page needs to know about its four row mutations: whether rows can act, and the refusal to show. */
export function useChainActions<TWrite>(
  publishState: MutationState,
  archiveState: MutationState,
  branchState: MutationState,
  revertState: MutationState,
  list: { fetching: boolean; stillShows: (write: TWrite) => boolean },
) {
  const stale = awaitsReread(list.fetching, [publishState, archiveState, branchState, revertState], list.stillShows);

  return {
    disabled:
      stale || publishState.isLoading || archiveState.isLoading || branchState.isLoading || revertState.isLoading,
    archiving: archiveState.isLoading,
    reverting: revertState.isLoading,
    refusal: latestRefusal(publishState, archiveState, branchState, revertState),
  };
}
