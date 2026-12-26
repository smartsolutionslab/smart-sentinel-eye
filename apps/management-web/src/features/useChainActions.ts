import { latestRefusal } from './latestRefusal';

interface MutationState {
  isLoading: boolean;
  error?: unknown;
  startedTimeStamp?: number;
}

/** What a chain page needs to know about its four row mutations: whether any is in flight, and the refusal to show. */
export function useChainActions(
  publishState: MutationState,
  archiveState: MutationState,
  branchState: MutationState,
  revertState: MutationState,
) {
  return {
    disabled: publishState.isLoading || archiveState.isLoading || branchState.isLoading || revertState.isLoading,
    archiving: archiveState.isLoading,
    reverting: revertState.isLoading,
    refusal: latestRefusal(publishState, archiveState, branchState, revertState),
  };
}
